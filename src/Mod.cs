using System.Collections.Generic;
using MelonLoader;
using UnityEngine;

[assembly: MelonInfo(typeof(PrecinctMP.Mod), "PrecinctMP", "0.8.8", "Anthony")]
[assembly: MelonGame(null, null)] // nom exact du jeu/éditeur à renseigner une fois connu

namespace PrecinctMP
{
    /// <summary>
    /// Mod multijoueur expérimental pour The Precinct.
    /// v0.1 : connexion à deux, on se voit et on se déplace ensemble.
    /// v0.2 : vrai modèle animé du policier à pied, vraie voiture avec livrée.
    /// v0.2.1 : actions ponctuelles (menotter, tirer, sauter...) via l'état d'animation.
    /// v0.2.2 : monde partagé étape 1 — heure et météo de l'hôte imposées aux clients.
    /// v0.3.0 : étapes 2-3 — crimes/appels et suspects de l'hôte partagés, crimes du client coupés.
    /// v0.4.0 : étape 4 — le client agit sur les suspects (se rendre, plaquer, menotter, fouiller, tirer).
    /// v0.5.0 : appels radio entre joueurs (renfort, poursuite, coups de feu, officier à terre).
    /// v0.6.0 : trafic partagé (zone commune près de l'hôte + véhicules importants, collisions).
    /// v0.7.0 : mode passager, voitures des joueurs visibles, peintures synchronisées.
    /// v0.8.0 : garde-robe (tenue, couvre-chef, lunettes) visible par les autres joueurs.
    ///
    /// F8  = débuter une session   F9 = rejoindre   F10 = quitter
    /// F5  = garde-robe   F6  = touches du mod   F7 = diagnostic   F11 = afficher/masquer le HUD
    /// </summary>
    public class Mod : MelonMod
    {
        private MelonPreferences_Entry<string> _name, _hostIp, _playerObject;
        private MelonPreferences_Entry<int> _port;
        private MelonPreferences_Entry<float> _minVehicleMass, _shotDamage;
        private MelonPreferences_Entry<bool> _runInBackground, _wardrobeOnConnect;
        private MelonPreferences_Entry<string> _language;
        private MelonPreferences_Entry<string> _keySurrender, _keyTackle, _keyRestrain, _keySearch, _keyRadio, _keyAccept, _keyRefuse, _keyPassenger;
        private readonly PassengerMode _passenger = new PassengerMode();
        private readonly KeyBindings _keys = new KeyBindings();
        private readonly ClientActions _clientActions = new ClientActions();

        private readonly NetSession _session = new NetSession();
        private readonly LocalPlayer _local = new LocalPlayer();
        private readonly RemotePlayers _remotes = new RemotePlayers();
        private readonly List<string> _feed = new List<string>();
        private readonly WorldSync _world = new WorldSync();
        private readonly SharedWorldView _sharedView = new SharedWorldView();
        private readonly ClientTraffic _clientTraffic = new ClientTraffic();
#if IL2CPP
        private readonly HostCrimes _hostCrimes = new HostCrimes();
        private HostActions _hostActions;
        private HostTraffic _hostTraffic;
#endif
        private readonly JoinDialog _joinDialog = new JoinDialog();
        private readonly HostDialog _hostDialog = new HostDialog();
        private readonly KeysDialog _keysDialog = new KeysDialog();
        private readonly RadioDialog _radioDialog = new RadioDialog();
        private readonly WardrobeDialog _wardrobeDialog = new WardrobeDialog();
        private bool _wardrobePending, _wasConnected;
        private BackupRadio _radio;
        private bool AnyDialogOpen => _joinDialog.IsOpen || _hostDialog.IsOpen || _keysDialog.IsOpen || _radioDialog.IsOpen || _wardrobeDialog.IsOpen;

        private const float SendInterval = 1f / 20f;
        private float _nextSend;
        private bool _showHud = true;

        public override void OnInitializeMelon()
        {
            var cat = MelonPreferences.CreateCategory("PrecinctMP");
            _name = cat.CreateEntry("PlayerName", "", "Name shown to other players (empty = Steam name). Editable in F8 / F9");
            _hostIp = cat.CreateEntry("HostIp", "127.0.0.1", "Host IP (for F9)");
            _port = cat.CreateEntry("Port", 7777, "UDP port");
            _playerObject = cat.CreateEntry("PlayerObjectName", "", "Player GameObject name if auto-detection fails (see F7)");
            _minVehicleMass = cat.CreateEntry("MinVehicleMass", 500f, "Minimum Rigidbody mass to count as a car");
            _keySurrender = cat.CreateEntry("KeyOrderSurrender", "Y", "Client: order a suspect to surrender");
            _keyTackle = cat.CreateEntry("KeyTackle", "U", "Client: tackle a suspect");
            _keyRestrain = cat.CreateEntry("KeyRestrain", "I", "Client: restrain a suspect");
            _keySearch = cat.CreateEntry("KeySearch", "O", "Client: search a suspect");
            _shotDamage = cat.CreateEntry("ShotDamage", 35f, "Client: damage of a shot on a host suspect");
            _runInBackground = cat.CreateEntry("RunInBackground", true,
                "During a session: the game keeps running (no pause) when its window is in the background");
            _keyRadio = cat.CreateEntry("KeyRadio", "B", "Open the radio (call other players)");
            _keyAccept = cat.CreateEntry("KeyAcceptCall", "N", "Accept a radio call");
            _keyRefuse = cat.CreateEntry("KeyRefuseCall", "K", "Refuse a radio call");
            _keyPassenger = cat.CreateEntry("KeyPassenger", "G", "Passenger: backup key, works alongside the game Interact key");
            _wardrobeOnConnect = cat.CreateEntry("WardrobeOnConnect", true, "Open the wardrobe when a session starts (otherwise F5)");
            _language = cat.CreateEntry("Language", L.Auto, "Mod language: auto (game language), fr or en. Also in the Options window (F6)");
            L.Set(_language.Value);
            var keyEntries = new[] { _keySurrender, _keyTackle, _keyRestrain, _keySearch, _keyRadio, _keyAccept, _keyRefuse, _keyPassenger };
            _keys.FromArray(System.Array.ConvertAll(keyEntries, e => e.Value));

            _keysDialog.OnSave = (k, lang) =>
            {
                for (int i = 0; i < keyEntries.Length; i++) keyEntries[i].Value = k[i];
                _language.Value = lang;
                L.Set(lang);
                _keys.FromArray(k);
                MelonPreferences.Save();
                Feed(L.T("Options enregistrées.", "Options saved."));
            };

            _wardrobeDialog.OnSaved = look =>
            {
                _local.RefreshLookNow();
                Feed(L.T("Tenue : ", "Outfit: ") + Appearance.ClothesName(look.Clothes));
            };

            // Radio entre joueurs
            _radio = new BackupRadio(_session, NameOf,
                id => _remotes.TryGetPosition(id, out var p) ? p : (Vector3?)null, Feed);
            _radioDialog.OnCall = kind =>
            {
                if (_local.Player != null) _radio.SendCall(kind, _local.Vehicle != null ? _local.Vehicle.position : _local.Player.position);
            };
            _radioDialog.OnCancelCall = () => _radio.CancelMyCall();

            _session.StateReceived += _remotes.OnState;
            _session.PlayerJoined += (id, n) => { _remotes.Add(id, n); Feed(L.T($"{n} a rejoint la patrouille", $"{n} joined the patrol")); };
            _session.PlayerLeft += id => { _remotes.Remove(id); Feed(L.T($"{NameOf(id)} est parti", $"{NameOf(id)} left")); };
            _session.ChatReceived += (id, t) => Feed($"{NameOf(id)} : {t}");
            _session.WorldReceived += _world.Apply;
            _session.ClientAccepted += _ => _world.ForceSendSoon();
            _session.IncidentsReceived += _sharedView.OnIncidents;
            _session.SuspectsReceived += _sharedView.OnSuspects;
            _session.ActionResultReceived += r => Feed((r.Ok ? "" : L.T("Refusé : ", "Refused: ")) + L.Pick(r.Message));
            _session.TrafficReceived += _clientTraffic.OnTraffic;
#if IL2CPP
            _hostTraffic = new HostTraffic(_hostCrimes,
                id => _remotes.TryGetPosition(id, out var tp) ? tp : (Vector3?)null);
#endif
#if IL2CPP
            CrimeSuppression.Install(HarmonyInstance);
            BackgroundRunner.Install(HarmonyInstance);
            ClientActions.Install(HarmonyInstance);
            _hostActions = new HostActions(_hostCrimes,
                id => _remotes.TryGetPosition(id, out var p) ? p : (Vector3?)null);
            _session.ActionRequested += (clientId, req) =>
            {
                var res = _hostActions.Execute(clientId, req);
                _session.SendActionResult(clientId, res);
                if (res.Ok && req.Action != SuspectAction.Shoot) Feed($"{NameOf(clientId)} : {L.Pick(res.Message)}");
            };
#endif

            _joinDialog.OnJoin = (ip, port, name) =>
            {
                // Mémorise pour la prochaine fois
                _hostIp.Value = ip;
                _port.Value = port;
                SaveName(name);
                MelonPreferences.Save();
                _remotes.Clear();
                _session.Join(ip, port, name);
            };

            _hostDialog.OnStart = (port, name) =>
            {
                _port.Value = port;
                SaveName(name);
                MelonPreferences.Save();
                _remotes.Clear();
                _session.Host(port, name);
            };
            _hostDialog.OnStop = () => { _session.Stop(); _remotes.Clear(); };

            LoggerInstance.Msg("PrecinctMP loaded. F8 host, F9 join, F10 leave, F5 wardrobe, F6 options, F7 diagnostic.");
        }

        public override void OnUpdate()
        {
            HandleKeys();
            BackgroundRunner.Update(_runInBackground.Value && _session.IsActive);
            BackgroundRunner.Tick(_session.IsActive);
            _joinDialog.Tick();
            _hostDialog.Tick();
            _keysDialog.Tick();
            _radioDialog.Tick();
            _wardrobeDialog.Tick();

            L.Refresh();
            _session.Poll();
            LogPlayerDetection();
            _local.Update(_playerObject.Value, _minVehicleMass.Value);
            _remotes.SetTemplate(_local.Player, _local.BodyAnimator);
            UpdateWardrobeOnConnect();

            if (_session.IsHost && _world.TryCaptureForSend(out var ws)) _session.SendWorld(ws);
            if (!_session.IsActive && _world.Status.Length > 0) _world.Reset(); // session terminée

            // Monde partagé : l'hôte envoie ses crimes/suspects, le client coupe les siens
#if IL2CPP
            if (_session.IsHost)
            {
                _hostCrimes.Tick(_session);
                _hostTraffic.Tick(_session); // après les crimes : connaît les voitures des suspects
            }
            bool clientConnected = _session.IsActive && !_session.IsHost && _session.IsConnected;
            CrimeSuppression.SetActive(clientConnected);
#endif
            if (!_session.IsActive)
            {
                if (_sharedView.SuspectCount > 0 || _sharedView.IncidentCount > 0) _sharedView.Clear();
                _radio.Clear();
#if IL2CPP
                if (_hostCrimes.IncidentCount > 0 || _hostCrimes.SuspectCount > 0) _hostCrimes.Reset();
                _hostTraffic.Reset();
#endif
            }
            _sharedView.Update();
            if (!_session.IsActive) { if (_clientTraffic.Count > 0 || _clientTraffic.ZoneActive) _clientTraffic.Clear(); }
            else if (!_session.IsHost) _clientTraffic.Update();
            _radio.Update(_local.Player != null ? (_local.Vehicle != null ? _local.Vehicle.position : _local.Player.position) : (Vector3?)null);
            UpdateWaypoint();
            if (!AnyDialogOpen) _clientActions.Update(_session, _sharedView, _local, _keys, _shotDamage.Value);
            if (_session.IsConnected) { if (!AnyDialogOpen) _passenger.Update(_remotes, _local, _keys, Feed); }
            else _passenger.Clear(Feed);

            if (_session.IsConnected && Time.unscaledTime >= _nextSend)
            {
                _nextSend = Time.unscaledTime + SendInterval;
                if (_local.TryGetState(out var s)) { _passenger.Decorate(ref s); _session.SendState(s); }
            }

            _remotes.Update();
        }

        private bool _guiBroken;

        public override void OnGUI()
        {
            if ((!_showHud && !AnyDialogOpen) || _guiBroken) return;
            try { DrawHud(); }
            catch (System.Exception e)
            {
                // IMGUI peut être "strippé" dans les builds IL2CPP : on coupe le HUD
                // sans faire planter le reste du mod.
                _guiBroken = true;
                _joinDialog.Close();
                _hostDialog.Close();
                _keysDialog.Close();
                _radioDialog.Close();
                _wardrobeDialog.Cancel();
                LoggerInstance.Warning("HUD disabled (IMGUI unavailable): " + e.Message);
            }
        }

        private void DrawHud()
        {
            if (!AnyDialogOpen)
            {
                _sharedView.DrawSuspectLabels();
                _clientActions.DrawPrompt();
                DrawPassengerPrompt();
                _radio.Draw(_keys);
                _sharedView.DrawHud(Screen.width - 350, 10);
            }
            if (_joinDialog.IsOpen) { _joinDialog.Draw(); return; }
            if (_hostDialog.IsOpen) { _hostDialog.Draw(); return; }
            if (_keysDialog.IsOpen) { _keysDialog.Draw(); return; }
            if (_radioDialog.IsOpen) { _radioDialog.Draw(); return; }
            if (_wardrobeDialog.IsOpen) { _wardrobeDialog.Draw(); return; }
            _remotes.DrawLabels();

            string status = !_session.IsActive ? L.T("hors ligne (F8 héberger / F9 rejoindre)", "offline (F8 host / F9 join)")
                : _session.IsHost ? L.T($"HÔTE port {_port.Value}", $"HOST port {_port.Value}")
                : _session.IsConnected ? L.T($"connecté à {_hostIp.Value}", $"connected to {_hostIp.Value}")
                : L.T("connexion...", "connecting...");
            string player = _local.Player == null ? L.T("joueur NON détecté (F7)", "player NOT detected (F7)")
                : _local.Vehicle != null ? L.T($"en voiture ({_local.VehicleName})", $"driving ({_local.VehicleName})") : L.T("à pied", "on foot");
            if (_local.Player != null) player += _local.UsingGameApi ? "" : L.T(" [mode générique]", " [generic mode]");

            string traffic = TrafficStatus();
            int extra = (_world.Status.Length > 0 ? 1 : 0) + (traffic.Length > 0 ? 1 : 0);
            GUI.Box(new Rect(10, 10, 330, 70 + (_feed.Count + extra) * 18), "PrecinctMP 0.8.8");
            GUI.Label(new Rect(20, 32, 310, 20), L.T("Réseau : ", "Network: ") + status);
            GUI.Label(new Rect(20, 50, 310, 20), L.T($"Local : {player}, {_remotes.Count} autre(s) joueur(s)", $"Local: {player}, {_remotes.Count} other player(s)"));
            int line = 0;
            if (_world.Status.Length > 0)
                GUI.Label(new Rect(20, 72 + line++ * 18, 310, 20), L.T("Monde : ", "World: ") + _world.Status);
            if (traffic.Length > 0)
                GUI.Label(new Rect(20, 72 + line++ * 18, 310, 20), L.T("Trafic : ", "Traffic: ") + traffic);
            for (int i = 0; i < _feed.Count; i++)
                GUI.Label(new Rect(20, 72 + line++ * 18, 310, 20), _feed[i]);
        }

        public override void OnLateUpdate() => _passenger.LateUpdate();

        private void DrawPassengerPrompt()
        {
            if (_passenger.Prompt.Length == 0) return;
            float w = 460f;
            GUI.Box(new Rect((Screen.width - w) / 2f, Screen.height - 160f, w, 30f), "");
            GUI.Label(new Rect((Screen.width - w) / 2f + 12f, Screen.height - 155f, w - 24f, 22f), _passenger.Prompt);
        }

        private string TrafficStatus()
        {
            if (!_session.IsActive) return "";
#if IL2CPP
            if (_session.IsHost) return _session.HasClients ? L.T($"{_hostTraffic.LastSentCount} voiture(s) partagée(s)", $"{_hostTraffic.LastSentCount} car(s) shared") : "";
#endif
            return _clientTraffic.ZoneActive ? L.T($"zone commune, {_clientTraffic.Count} voiture(s) de l'hôte", $"shared zone, {_clientTraffic.Count} host car(s)") : L.T("chacun son trafic (hôte loin)", "own traffic (host far away)");
        }

        public override void OnApplicationQuit()
        {
            _passenger.Clear(Feed);
            _clientTraffic.Clear();
            BackgroundRunner.Update(false);
            _joinDialog.Close();
            _hostDialog.Close();
            _keysDialog.Close();
            _radioDialog.Close();
            _wardrobeDialog.Cancel();
#if IL2CPP
            CrimeSuppression.SetActive(false);
#endif
            _session.Stop();
        }

        private void HandleKeys()
        {
            if (Hotkeys.Pressed(Hotkeys.F8))
            {
                if (_guiBroken) { _remotes.Clear(); _session.Host(_port.Value, PlayerName.Effective(_name.Value)); } // pas d'IMGUI : démarrage direct
                else if (_hostDialog.IsOpen) _hostDialog.Close();
                else { _joinDialog.Close(); _keysDialog.Close(); _radioDialog.Close(); _wardrobeDialog.Cancel(); _hostDialog.Open(_port.Value, _session.IsActive && _session.IsHost, PlayerName.Effective(_name.Value)); }
            }
            if (Hotkeys.Pressed(Hotkeys.F9))
            {
                if (_guiBroken) { _remotes.Clear(); _session.Join(_hostIp.Value, _port.Value, PlayerName.Effective(_name.Value)); } // pas d'IMGUI : connexion directe
                else if (_joinDialog.IsOpen) _joinDialog.Close();
                else { _hostDialog.Close(); _keysDialog.Close(); _radioDialog.Close(); _wardrobeDialog.Cancel(); _joinDialog.Open(_hostIp.Value, _port.Value, PlayerName.Effective(_name.Value)); }
            }
            if (Hotkeys.Pressed(Hotkeys.F6) && !_guiBroken)
            {
                if (_keysDialog.IsOpen) _keysDialog.Close();
                else { _joinDialog.Close(); _hostDialog.Close(); _radioDialog.Close(); _wardrobeDialog.Cancel(); _keysDialog.Open(_keys); }
            }
            if (Hotkeys.Pressed(Hotkeys.F5) && !_guiBroken)
            {
                if (_wardrobeDialog.IsOpen) _wardrobeDialog.Cancel();
                else { _joinDialog.Close(); _hostDialog.Close(); _radioDialog.Close(); _keysDialog.Close(); _wardrobeDialog.Open(false); }
            }
            if (Hotkeys.Pressed(Hotkeys.F10)) { _session.Stop(); _remotes.Clear(); }

            // Radio : touches lettres, ignorées quand une fenêtre du mod est ouverte
            if (!AnyDialogOpen && !_guiBroken)
            {
                if (Hotkeys.Pressed(_keys.RadioVk))
                {
                    if (_session.IsConnected) _radioDialog.Open(_radio.HasActiveCall);
                    else Feed(L.T("Radio : lance ou rejoins une session d'abord (F8 / F9).", "Radio: host or join a session first (F8 / F9)."));
                }
                if (_radio.HasPendingCall)
                {
                    if (Hotkeys.Pressed(_keys.AcceptVk)) _radio.Answer(true);
                    else if (Hotkeys.Pressed(_keys.RefuseVk)) _radio.Answer(false);
                }
            }
            if (Hotkeys.Pressed(Hotkeys.F7)) SafeDump();
            if (Hotkeys.Pressed(Hotkeys.F11)) _showHud = !_showHud;
        }

        /// <summary>Ouvre la garde-robe une fois connecté, dès que le personnage est là et qu'aucune fenêtre n'est ouverte.</summary>
        private void UpdateWardrobeOnConnect()
        {
            bool connected = _session.IsActive && _session.IsConnected;
            if (connected && !_wasConnected && _wardrobeOnConnect.Value && !_guiBroken) _wardrobePending = true;
            if (!connected) _wardrobePending = false;
            _wasConnected = connected;
            if (_wardrobePending && _local.Player != null && !AnyDialogOpen)
            {
                _wardrobePending = false;
                _wardrobeDialog.Open(true);
            }
        }

        /// <summary>
        /// Point GPS du mod : l'appel radio accepté en priorité, sinon (client) le suspect poursuivi
        /// par l'hôte. Le point suit sa cible ; il disparaît quand il n'y a plus de cible.
        /// </summary>
        private void UpdateWaypoint()
        {
            Vector3? target = _radio.WaypointTarget;
            if (!target.HasValue && _session.IsConnected && !_session.IsHost && _local.Player != null)
                target = _sharedView.PursuitTarget(_local.Player.position);
            if (target.HasValue) GameMap.SetWaypoint(target.Value, 25f);
            else GameMap.ClearOurWaypoint();
        }

        private void SafeDump()
        {
            try { Diagnostics.Dump(_local); }
            catch (System.Exception e) { LoggerInstance.Error("Diagnostic failed: " + e); }
        }

        private bool _lastDetected, _lastInVehicle;

        /// <summary>Écrit dans le log quand la détection change (utile si le HUD est coupé).</summary>
        private void LogPlayerDetection()
        {
            bool det = _local.Player != null, veh = _local.Vehicle != null;
            if (det != _lastDetected) LoggerInstance.Msg(det ? $"Player detected: {_local.Player.name} ({(_local.UsingGameApi ? "game API" : "generic mode")})" : "Player lost");
            if (veh != _lastInVehicle) LoggerInstance.Msg(veh ? $"Entered: {_local.VehicleName}" : "Left the vehicle");
            _lastDetected = det; _lastInVehicle = veh;
        }

        /// <summary>Le pseudo Steam n'est pas enregistré tel quel : il suivra un changement de pseudo Steam.</summary>
        private void SaveName(string name)
        {
            string steam = PlayerName.Steam();
            _name.Value = steam != null && name == steam ? "" : name;
        }

        private string NameOf(byte id) => _session.Names.TryGetValue(id, out var n) ? n : L.T("Joueur ", "Player ") + id;

        private void Feed(string line)
        {
            _feed.Add(line);
            if (_feed.Count > 5) _feed.RemoveAt(0);
        }
    }
}
