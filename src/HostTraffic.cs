#if IL2CPP
using System;
using System.Collections.Generic;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrecinctMP
{
    /// <summary>
    /// Hôte : partage son trafic avec les clients proches.
    ///
    ///  - Zone commune : un client à moins de ZoneRadius de l'hôte reçoit les voitures
    ///    de l'hôte situées autour de lui (rayon ShareRadius), et coupe son propre trafic
    ///    dans cette zone. Plus loin, chacun garde son trafic (le jeu de l'hôte ne fait de
    ///    toute façon vivre la ville qu'autour de l'hôte).
    ///  - Véhicules importants (arrêtés, interpellés, accidentés, en fuite, en panique...)
    ///    envoyés en priorité, et visibles un peu plus loin.
    ///  - Les voitures des suspects sont exclues (déjà envoyées avec les suspects).
    ///
    /// Recherche des voitures : OverlapSphere limité à la couche physique des véhicules,
    /// une fois par seconde par client ; positions lues 10 fois par seconde.
    /// </summary>
    public class HostTraffic
    {
        public const float ZoneRadius = 220f;     // distance hôte-client pour activer la zone commune
        public const float ShareRadius = 150f;    // voitures envoyées autour du client
        public const float ImportantRadius = 250f;
        private const float SendInterval = 0.1f, DiscoverInterval = 1f;
        private float _nextPaintRound;

        private class ClientZone
        {
            public float NextDiscover;
            public readonly List<VehicleController> Cars = new List<VehicleController>();
            public readonly List<TrafficCar> Buffer = new List<TrafficCar>();
            public bool WasActive;
            public float NextIdleSend;
        }

        private readonly Dictionary<byte, ClientZone> _zones = new Dictionary<byte, ClientZone>();
        private readonly Dictionary<IntPtr, ushort> _ids = new Dictionary<IntPtr, ushort>();
        private ushort _nextId = 1;
        private float _nextSend;
        private int _vehicleMask = 0;
        private bool _warned;

        private readonly HostCrimes _crimes;
        private readonly Func<byte, Vector3?> _clientPos;

        public HostTraffic(HostCrimes crimes, Func<byte, Vector3?> clientPosition)
        {
            _crimes = crimes;
            _clientPos = clientPosition;
        }

        public int LastSentCount { get; private set; }

        public void Tick(NetSession session)
        {
            if (!session.HasClients) return;
            float now = Time.unscaledTime;
            if (now < _nextSend) return;
            _nextSend = now + SendInterval;

            try
            {
                var hostGo = GameApi.PlayerObject();
                if (hostGo == null) return;
                Vector3 hostPos = hostGo.transform.position;
                var hostVehicle = GameApi.PlayerVehicle();
                EnsureVehicleMask();

                LastSentCount = 0;
                // Peintures envoyées toutes les 1,5 s seulement (les textes sont longs)
                bool paintRound = now >= _nextPaintRound;
                if (paintRound) _nextPaintRound = now + 1.5f;
                foreach (byte id in new List<byte>(session.ClientIds))
                {
                    if (!_zones.TryGetValue(id, out var z)) { z = new ClientZone(); _zones[id] = z; }
                    var cp = _clientPos(id);
                    bool active = cp.HasValue && Vector3.Distance(cp.Value, hostPos) <= ZoneRadius;

                    z.Buffer.Clear();
                    if (active)
                    {
                        if (now >= z.NextDiscover) { z.NextDiscover = now + DiscoverInterval; Discover(z, cp.Value); }
                        Collect(z, cp.Value, hostVehicle);
                        if (!paintRound)
                            for (int i = 0; i < z.Buffer.Count; i++) { var c = z.Buffer[i]; c.Paint = ""; z.Buffer[i] = c; }
                    }

                    // On envoie aussi quand la zone se ferme, pour que le client relance son trafic
                    bool idleTick = now >= z.NextIdleSend;
                    if (idleTick) z.NextIdleSend = now + 1f;
                    if (active || z.WasActive || idleTick)
                    {
                        session.SendTrafficTo(id, active, cp ?? hostPos, ShareRadius, z.Buffer);
                        LastSentCount += z.Buffer.Count;
                    }
                    z.WasActive = active;
                }
            }
            catch (Exception e) { Warn("partage du trafic", e); }
        }

        public void Reset()
        {
            _zones.Clear();
            _ids.Clear();
            _nextId = 1;
        }

        /// <summary>Couche(s) physique(s) des voitures, apprises sur un véhicule existant.</summary>
        private void EnsureVehicleMask()
        {
            if (_vehicleMask != 0) return;
            var any = GameApi.PlayerVehicle() ?? Object.FindObjectOfType<VehicleController>();
            if (any == null) return;
            int mask = 0;
            foreach (var c in any.GetComponentsInChildren<Collider>(true))
                if (c != null && !c.isTrigger) mask |= 1 << c.gameObject.layer;
            _vehicleMask = mask != 0 ? mask : ~0;
            MelonLogger.Msg($"[MP] Trafic partagé : masque des véhicules = 0x{_vehicleMask:X}");
        }

        /// <summary>Liste les voitures autour du client (une fois par seconde).</summary>
        private void Discover(ClientZone z, Vector3 center)
        {
            z.Cars.Clear();
            var seen = new HashSet<IntPtr>();
            var cols = Physics.OverlapSphere(center, ImportantRadius, _vehicleMask != 0 ? _vehicleMask : ~0);
            for (int i = 0; i < cols.Length; i++)
            {
                var col = cols[i];
                if (col == null || col.isTrigger) continue;
                var vc = col.GetComponentInParent<VehicleController>();
                if (vc == null || !seen.Add(vc.Pointer)) continue;
                z.Cars.Add(vc);
            }
        }

        /// <summary>Construit la liste à envoyer : importants d'abord, puis les plus proches.</summary>
        private void Collect(ClientZone z, Vector3 center, VehicleController hostVehicle)
        {
            var scored = new List<(TrafficCar car, float score)>();
            foreach (var vc in z.Cars)
            {
                if (vc == null) continue;
                if (hostVehicle != null && vc.Pointer == hostVehicle.Pointer) continue; // déjà envoyée comme voiture de l'hôte
                if (_crimes.SuspectVehicles.Contains(vc.Pointer)) continue;            // déjà envoyée avec le suspect

                var rb = vc.GetRigidbody();
                var t = rb != null ? rb.transform : vc.transform;
                Vector3 pos = t.position;
                float dist = Vector3.Distance(pos, center);
                Vector3 vel = rb != null ? rb.velocity : Vector3.zero;
                int occupants = SafeInt(() => vc.GetNumOccupants());

                bool important = IsImportant(vc, occupants, vel);
                if (dist > (important ? ImportantRadius : ShareRadius)) continue;
                // Voitures garées immobiles : chacun garde les siennes (sinon doublons)
                if (!important && occupants == 0 && vel.sqrMagnitude < 0.25f) continue;

                scored.Add((new TrafficCar
                {
                    Id = IdOf(vc.Pointer),
                    VehicleType = (short)SafeInt(() => (int)vc.GetVehicleType()),
                    Livery = (byte)SafeInt(() => (int)vc.GetCurrentlyAppliedLivery()),
                    Important = important,
                    Pos = pos,
                    Rot = t.rotation,
                    Vel = vel,
                    Prefab = PrefabName(vc),
                    Paint = VehicleVisual.PaintIdOf(vc),
                }, (important ? 0f : 1000f) + dist));
            }
            scored.Sort((a, b) => a.score.CompareTo(b.score));
            for (int i = 0; i < scored.Count && i < TrafficProtocol.MaxCars; i++) z.Buffer.Add(scored[i].car);
        }

        /// <summary>Véhicule « important » : sort de la circulation normale.</summary>
        private static bool IsImportant(VehicleController vc, int occupants, Vector3 vel)
        {
            try
            {
                var brain = vc.GetComponentInChildren<AIVehicleBrain>();
                if (brain != null)
                {
                    if (brain.IsForcedToPullOver()) return true;
                    var st = brain.GetCurrentStateType();
                    switch (st)
                    {
                        case AIVehicleStateType.PullOver:
                        case AIVehicleStateType.Panic:
                        case AIVehicleStateType.CriminalFlee:
                        case AIVehicleStateType.ChaseTarget:
                        case AIVehicleStateType.Stop:
                        case AIVehicleStateType.StopAndExit:
                        case AIVehicleStateType.StopAfterCollision:
                        case AIVehicleStateType.Pit:
                        case AIVehicleStateType.Race:
                        case AIVehicleStateType.TowTargetVehicle:
                            return true;
                    }
                }
                // Voiture vide qui bouge encore (percutée, abandonnée en roue libre)
                if (occupants == 0 && vel.sqrMagnitude > 1f) return true;
            }
            catch { }
            return false;
        }

        private readonly Dictionary<IntPtr, string> _prefabNames = new Dictionary<IntPtr, string>();

        /// <summary>Nom du modèle sans « (Clone) » ni numéro de pool.</summary>
        private string PrefabName(VehicleController vc)
        {
            if (_prefabNames.TryGetValue(vc.Pointer, out var n)) return n;
            n = VehicleVisual.CleanName(vc.gameObject.name);
            if (_prefabNames.Count > 2000) _prefabNames.Clear();
            _prefabNames[vc.Pointer] = n;
            return n;
        }

        private ushort IdOf(IntPtr p)
        {
            if (_ids.TryGetValue(p, out var id)) return id;
            if (_ids.Count > 2000) _ids.Clear(); // les voitures du jeu sont recyclées : on repart à zéro
            id = _nextId++;
            if (_nextId == 0) _nextId = 1;
            _ids[p] = id;
            return id;
        }

        private static int SafeInt(Func<int> f) { try { return f(); } catch { return 0; } }

        private void Warn(string what, Exception e)
        {
            if (_warned) return;
            _warned = true;
            MelonLogger.Warning($"[MP] Trafic partagé indisponible ({what}) : {e.Message}");
        }
    }
}
#endif
