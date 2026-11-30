using System;
using System.Collections.Generic;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Mode passager : monter dans la voiture d'un autre joueur.
    /// La voiture de l'autre n'est qu'une copie visuelle (pas de portes ni de sièges pour le jeu),
    /// donc le mod gère lui-même le trajet :
    ///  - ton personnage est masqué, sa physique et tes commandes sont coupées ;
    ///  - à chaque image, il est placé au siège passager de la voiture du conducteur :
    ///    la caméra du jeu le suit, tu vois la route ;
    ///  - les autres joueurs reçoivent « passager de X » et ne t'affichent plus.
    /// Descente : touche passager, ou automatiquement si le conducteur sort / se déconnecte.
    /// </summary>
    public class PassengerMode
    {
        private const float EnterRange = 4.5f;
        private static readonly Vector3 SeatOffset = new Vector3(0.45f, 0.35f, -0.1f); // côté passager avant
        private static readonly Vector3 ExitOffset = new Vector3(2.6f, 0.2f, 0f);       // à droite de la voiture

        public bool Active { get; private set; }
        public byte DriverId { get; private set; }
        public string Prompt { get; private set; } = "";

        private string _driverName;
        private Transform _car;
        private GameObject _player;
        private readonly List<Renderer> _hidden = new List<Renderer>();
        private UnityEngine.CharacterController _cc;
        private bool _ccWasEnabled;
        private Rigidbody _rb;
        private Vector3 _lastCarPos, _exitPos;
        private Quaternion _lastCarRot = Quaternion.identity, _exitRot = Quaternion.identity;
        private bool _rbWasKinematic;

        public void Update(RemotePlayers remotes, LocalPlayer local, KeyBindings keys, Action<string> feed)
        {
            Prompt = "";
            if (!Active)
            {
                if (local.Player == null || local.Vehicle != null) return;
                Vector3 me = local.Player.position;
                (byte id, string name, Transform car) best = default;
                float bestD = EnterRange;
                foreach (var d in remotes.Drivers())
                {
                    float dist = Vector3.Distance(me, d.car.position);
                    if (dist <= bestD) { bestD = dist; best = d; }
                }
                if (best.car == null) return;

                Prompt = $"[{KeyLabel(keys)}] " + L.T($"Monter en passager avec {best.name}", $"Ride as passenger with {best.name}");
                if (KeyPressed(keys)) Enter(best.id, best.name, best.car, local.Player.gameObject, feed);
                return;
            }

            _car = remotes.DriverCar(DriverId);
            if (_car == null) { Exit(feed, L.T($"{_driverName} est descendu de la voiture.", $"{_driverName} left the car.")); return; }
            _lastCarPos = _car.position;
            _lastCarRot = _car.rotation;
            Prompt = $"[{KeyLabel(keys)}] " + L.T($"Descendre de la voiture de {_driverName}", $"Get out of {_driverName}'s car");
            if (KeyPressed(keys)) Exit(feed, L.T("Tu descends de la voiture.", "You get out of the car."));
        }

        /// <summary>
        /// Touche « monter dans un véhicule » DU JEU (lue dans Rewired, donc celle que tu as
        /// réglée dans les options du jeu). Repli sur la touche du mod si elle est introuvable.
        /// </summary>
        private static bool KeyPressed(KeyBindings keys)
        {
            // Les deux marchent : la touche du jeu (si elle a été trouvée) ET celle du mod (G par défaut).
            // L'action « monter » du jeu peut ne pas être celle détectée : la touche du mod reste un filet.
            bool game = GameKeys.EnterVehiclePressed();
            bool mod = Hotkeys.Pressed(keys.PassengerVk);
            return game || mod;
        }

        private static string KeyLabel(KeyBindings keys)
        {
            if (!GameKeys.Available || GameKeys.EnterVehicleKey.Length == 0 || GameKeys.EnterVehicleKey == keys.Passenger) return keys.Passenger;
            return GameKeys.EnterVehicleKey + " / " + keys.Passenger;
        }

        /// <summary>Après la logique du jeu : on recolle le personnage au siège passager.</summary>
        public void LateUpdate()
        {
            if (!Active || _car == null || _player == null) return;
            Vector3 seat = _car.TransformPoint(SeatOffset);
            _player.transform.SetPositionAndRotation(seat, _car.rotation);
            // Le corps physique doit suivre aussi : sinon, à la sortie, il ramène le joueur là où il est monté
            try { if (_rb != null) { _rb.position = seat; _rb.rotation = _car.rotation; } } catch { }
        }

        /// <summary>Complète l'état envoyé aux autres pendant le trajet.</summary>
        public void Decorate(ref PlayerState s)
        {
            if (!Active || _car == null) return;
            s.Passenger = true;
            s.DriverId = DriverId;
            s.InVehicle = false;
            s.Anim = null;
            s.AnimStates = null;
            s.Pos = _car.position;
            s.Rot = _car.rotation;
        }

        public void Clear(Action<string> feed)
        {
            if (Active) Exit(feed, L.T("Mode passager terminé.", "Passenger mode ended."));
        }

        private void Enter(byte id, string name, Transform car, GameObject player, Action<string> feed)
        {
            try
            {
                _lastCarPos = car.position;
                _lastCarRot = car.rotation;
                DriverId = id;
                _driverName = name;
                _car = car;
                _player = player;

                // Personnage masqué (il est dans la voiture)
                _hidden.Clear();
                foreach (var r in player.GetComponentsInChildren<Renderer>())
                    if (r != null && r.enabled) { r.enabled = false; _hidden.Add(r); }

                // Physique coupée : on le déplace nous-mêmes
                _cc = player.GetComponentInChildren<UnityEngine.CharacterController>();
                if (_cc != null) { _ccWasEnabled = _cc.enabled; _cc.enabled = false; }
                _rb = player.GetComponentInChildren<Rigidbody>();
                if (_rb != null) { _rbWasKinematic = _rb.isKinematic; _rb.isKinematic = true; }

#if IL2CPP
                GameApi.SetInputBlocked(true, "passenger");
#endif
                Active = true;
                feed(L.T($"Tu montes en passager avec {name}.", $"You ride as passenger with {name}."));
            }
            catch (Exception e)
            {
                MelonLoader.MelonLogger.Warning("[MP] Passenger mode failed: " + e.Message);
                Restore();
            }
        }

        private void Exit(Action<string> feed, string message)
        {
            try
            {
                if (_player != null)
                {
                    // Côté passager de la dernière position connue de la voiture (même si elle a disparu)
                    Vector3 carPos = _car != null ? _car.position : _lastCarPos;
                    Quaternion carRot = _car != null ? _car.rotation : _lastCarRot;
                    _exitPos = carPos + carRot * ExitOffset;
                    if (Physics.Raycast(_exitPos + Vector3.up * 2f, Vector3.down, out var hit, 6f, ~0, QueryTriggerInteraction.Ignore))
                        _exitPos.y = hit.point.y + 0.05f;
                    _exitRot = Quaternion.Euler(0f, carRot.eulerAngles.y, 0f);
                    _player.transform.SetPositionAndRotation(_exitPos, _exitRot);
                }
            }
            catch { }
            var rb = _rb;
            var player = _player;
            Restore();
            try
            {
                if (player != null)
                {
                    player.transform.SetPositionAndRotation(_exitPos, _exitRot);
                    if (rb != null) { rb.position = _exitPos; rb.rotation = _exitRot; if (!rb.isKinematic) { rb.velocity = Vector3.zero; rb.angularVelocity = Vector3.zero; } }
                    Physics.SyncTransforms();
                }
            }
            catch { }
            feed(message);
        }

        private void Restore()
        {
            foreach (var r in _hidden) if (r != null) r.enabled = true;
            _hidden.Clear();
            try { if (_cc != null) _cc.enabled = _ccWasEnabled; } catch { }
            try { if (_rb != null) _rb.isKinematic = _rbWasKinematic; } catch { }
            _cc = null;
            _rb = null;
#if IL2CPP
            GameApi.SetInputBlocked(false, "passenger");
#endif
            Active = false;
            _car = null;
            _player = null;
        }
    }
}
