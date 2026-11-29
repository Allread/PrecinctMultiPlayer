using System;
using System.Collections.Generic;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrecinctMP
{
    /// <summary>
    /// Client : affiche le trafic de l'hôte dans la zone commune.
    ///  - Zone active : le client coupe l'apparition de son propre trafic et fait
    ///    disparaître ses voitures PNJ en circulation dans la zone (jamais sa voiture,
    ///    la police ni les véhicules de mission). Hors zone : son trafic revient.
    ///  - Chaque voiture de l'hôte devient une copie visuelle (même modèle, même livrée)
    ///    avec une forme solide cinématique : on la percute, elle ne traverse pas.
    ///  - Copies réutilisées (pool) et créées au plus 2 par image pour éviter les à-coups.
    /// </summary>
    public class ClientTraffic
    {
        private const float CarTimeout = 1.5f, ZoneTimeout = 3f, DespawnInterval = 2f;
        private const int MaxCreatePerFrame = 2;

        private class Car
        {
            public ushort Id;
            public GameObject Go;
            public int Type, Livery;
            public string Prefab;
            public string PaintApplied;
            public int PaintTries;
            public TrafficCar Last;
            public float LastTime;
        }

        private readonly Dictionary<ushort, Car> _cars = new Dictionary<ushort, Car>();
        private readonly Dictionary<string, Stack<GameObject>> _pool = new Dictionary<string, Stack<GameObject>>();
        private readonly List<TrafficCar> _pendingCreate = new List<TrafficCar>();

        private bool _zoneActive;
        private Vector3 _zoneCenter;
        private float _zoneRadius;
        private float _zoneTime, _nextDespawn;

        public int Count => _cars.Count;
        public bool ZoneActive => _zoneActive;

        public void OnTraffic(bool zoneActive, Vector3 center, float radius, List<TrafficCar> cars)
        {
            _zoneActive = zoneActive;
            _zoneCenter = center;
            _zoneRadius = radius;
            _zoneTime = Time.time;

            foreach (var c in cars)
            {
                if (_cars.TryGetValue(c.Id, out var car))
                {
                    if (car.Type != c.VehicleType || car.Livery != c.Livery || car.Prefab != c.Prefab) { Release(car); _cars.Remove(c.Id); _pendingCreate.Add(c); continue; }
                    car.Last = c;
                    car.LastTime = Time.time;
                }
                else
                {
                    _pendingCreate.RemoveAll(p => p.Id == c.Id);
                    _pendingCreate.Add(c);
                }
            }
        }

        public void Update()
        {
            float now = Time.time, dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-12f * dt);

            // Fin de zone si l'hôte ne donne plus de nouvelles
            if (_zoneActive && now - _zoneTime > ZoneTimeout) _zoneActive = false;
            ApplyZone(now);

            // Créations différées (2 par image)
            int created = 0;
            for (int i = _pendingCreate.Count - 1; i >= 0 && created < MaxCreatePerFrame; i--)
            {
                var c = _pendingCreate[i];
                _pendingCreate.RemoveAt(i);
                if (_cars.ContainsKey(c.Id)) continue;
                var go = Acquire(c.VehicleType, c.Livery, c.Prefab);
                go.transform.SetPositionAndRotation(c.Pos, c.Rot);
                _cars[c.Id] = new Car { Id = c.Id, Go = go, Type = c.VehicleType, Livery = c.Livery, Prefab = c.Prefab, Last = c, LastTime = now };
                created++;
            }
            if (_pendingCreate.Count > TrafficProtocol.MaxCars * 2) _pendingCreate.Clear();

            // Déplacement lissé + retrait des voitures qui ne sont plus envoyées
            List<ushort> gone = null;
            foreach (var car in _cars.Values)
            {
                if (car.Go == null || now - car.LastTime > CarTimeout) { (gone ??= new List<ushort>()).Add(car.Id); continue; }
                var s = car.Last;
                if (!string.IsNullOrEmpty(s.Paint) && car.PaintApplied != s.Paint && car.PaintTries < 5)
                {
                    car.PaintTries++;
                    if (VehicleVisual.ApplyPaint(car.Go, s.Paint)) { car.PaintApplied = s.Paint; car.PaintTries = 0; }
                }
                Vector3 target = s.Pos + s.Vel * Mathf.Min(now - car.LastTime, 0.25f);
                var t = car.Go.transform;
                if ((t.position - target).sqrMagnitude > 25f * 25f) t.SetPositionAndRotation(target, s.Rot);
                else
                {
                    t.position = Vector3.Lerp(t.position, target, k);
                    t.rotation = Quaternion.Slerp(t.rotation, s.Rot, k);
                }
            }
            if (gone != null) foreach (var id in gone) { Release(_cars[id]); _cars.Remove(id); }
        }

        public void Clear()
        {
            foreach (var car in _cars.Values) Release(car);
            _cars.Clear();
            _pendingCreate.Clear();
            _zoneActive = false;
            ApplyZone(Time.time);
        }

        // ---------- Zone commune : trafic local coupé ----------

#if IL2CPP
        private bool _spawnDisabledByUs;
        private Il2Cpp.VehicleManager _vm;

        // Filtre « Roaming » seul : uniquement les voitures PNJ qui circulent.
        // (Le sens exact de la combinaison de plusieurs filtres n'est pas connu :
        // un seul filtre ne risque pas de toucher la voiture du joueur ou la police.)
        private const int DespawnFilter = 0x2;
#endif

        private void ApplyZone(float now)
        {
#if IL2CPP
            try
            {
                if (_vm == null) _vm = Object.FindObjectOfType<Il2Cpp.VehicleManager>();
                var spawning = _vm?.SpawningModule();
                if (spawning == null) return;

                if (_zoneActive)
                {
                    if (!_spawnDisabledByUs && !spawning.IsSpawningDisabled())
                    {
                        spawning.SetDisableSpawning(true);
                        _spawnDisabledByUs = true;
                        MelonLogger.Msg("[MP] Zone commune : trafic local coupé, trafic de l'hôte affiché.");
                    }
                    if (now >= _nextDespawn)
                    {
                        _nextDespawn = now + DespawnInterval;
                        spawning.DespawnAllVehiclesAtPoint(
                            (Il2Cpp.VehicleTrackingModule.GatherVehicleFilterFlags)DespawnFilter, _zoneCenter, _zoneRadius);
                    }
                }
                else if (_spawnDisabledByUs)
                {
                    spawning.SetDisableSpawning(false);
                    _spawnDisabledByUs = false;
                    MelonLogger.Msg("[MP] Fin de zone commune : trafic local rétabli.");
                }
            }
            catch (Exception e)
            {
                if (!_zoneWarned) { _zoneWarned = true; MelonLogger.Warning("[MP] Zone de trafic : " + e.Message); }
            }
#endif
        }
        private bool _zoneWarned;

        // ---------- Copies des voitures (pool) ----------

        private static string Key(int type, int livery, string prefab) => $"{type}|{livery}|{prefab}";

        private GameObject Acquire(int type, int livery, string prefab)
        {
            if (_pool.TryGetValue(Key(type, livery, prefab), out var stack))
            {
                while (stack.Count > 0)
                {
                    var g = stack.Pop();
                    if (g == null) continue;
                    g.SetActive(true);
                    return g;
                }
            }

            var go = VehicleVisual.Create(type, livery, $"MP_Traffic_{type}", prefab);
            if (go == null)
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.name = "MP_Traffic_Box";
                go.transform.localScale = new Vector3(1.9f, 1.4f, 4.6f);
                var r = go.GetComponent<Renderer>();
                if (r != null) r.material.color = new Color(0.6f, 0.6f, 0.65f);
                Object.DontDestroyOnLoad(go);
                AddKinematicBody(go, useExistingCollider: true);
            }
            else AddSolidShape(go);
            return go;
        }

        private void Release(Car car)
        {
            if (car.Go == null) return;
            car.Go.SetActive(false);
            var key = Key(car.Type, car.Livery, car.Prefab);
            if (!_pool.TryGetValue(key, out var stack)) { stack = new Stack<GameObject>(); _pool[key] = stack; }
            if (stack.Count < 6) stack.Push(car.Go); else Object.Destroy(car.Go);
            car.Go = null;
        }

        /// <summary>
        /// Forme solide : une boîte aux dimensions du modèle + un corps cinématique.
        /// La voiture copiée bloque et pousse la voiture du client, sans être déplacée par lui.
        /// </summary>
        private static void AddSolidShape(GameObject go)
        {
            try
            {
                // Boîte reprise de la vraie voiture (voir VehicleVisual.CopyBodyBox)
                var own = go.GetComponent<BoxCollider>();
                if (own != null) { own.enabled = true; AddKinematicBody(go, useExistingCollider: true); return; }

                var t = go.transform;
                t.SetPositionAndRotation(Vector3.zero, Quaternion.identity);
                Bounds b = default;
                bool has = false;
                foreach (var r in go.GetComponentsInChildren<MeshRenderer>())
                {
                    if (r == null || r.name.ToLowerInvariant().Contains("shadow") || r.name.ToLowerInvariant().Contains("light")) continue;
                    if (!has) { b = r.bounds; has = true; } else b.Encapsulate(r.bounds);
                }
                var box = go.AddComponent<BoxCollider>();
                if (has)
                {
                    box.center = b.center;
                    box.size = new Vector3(b.size.x * 0.85f, b.size.y * 0.85f, b.size.z * 0.92f);
                }
                else
                {
                    box.center = new Vector3(0f, 0.8f, 0f);
                    box.size = new Vector3(1.9f, 1.5f, 4.6f);
                }
                AddKinematicBody(go, useExistingCollider: true);
            }
            catch (Exception e) { MelonLogger.Warning("[MP] Collision du trafic impossible : " + e.Message); }
        }

        private static void AddKinematicBody(GameObject go, bool useExistingCollider)
        {
            var rb = go.GetComponent<Rigidbody>() ?? go.AddComponent<Rigidbody>();
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.None;
        }
    }
}
