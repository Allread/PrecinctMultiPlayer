using System;
using System.Linq;
using System.Reflection;
using MelonLoader;

namespace PrecinctMP
{
    /// <summary>
    /// Lit les actions du jeu dans Rewired (la bibliothèque de commandes du jeu), pour
    /// réutiliser SES touches plutôt que des touches propres au mod.
    /// Tout passe par réflexion : rien à référencer, et aucun plantage si une mise à jour
    /// change quelque chose (on retombe alors sur la touche de secours du mod).
    ///
    /// Au premier usage, la liste des actions est écrite dans le log : elle permet de
    /// vérifier laquelle a été retenue pour « monter dans un véhicule ».
    /// </summary>
    public static class GameKeys
    {
        private static bool _tried;
        private static object _player;          // Rewired.Player du joueur 1
        private static MethodInfo _getButtonDown;
        public static int EnterVehicleAction { get; private set; } = -1;
        public static string EnterVehicleName { get; private set; } = "";
        public static string EnterVehicleKey { get; private set; } = "";
        public static bool Available => EnterVehicleAction >= 0 && _player != null;

        /// <summary>La touche « monter / descendre d'un véhicule » du jeu vient d'être pressée ?</summary>
        public static bool EnterVehiclePressed()
        {
            Resolve();
            if (!Available) return false;
            try { return (bool)_getButtonDown.Invoke(_player, new object[] { EnterVehicleAction }); }
            catch { return false; }
        }

        private static PropertyInfo _isPlaying;
        private static bool _playingWarned, _wasPlaying = true;

        /// <summary>
        /// Active / coupe toutes les commandes du joueur dans Rewired (Player.isPlaying).
        /// Sert pendant la saisie dans les fenêtres du mod.
        /// </summary>
        public static void SetGameInputEnabled(bool on)
        {
            Resolve();
            if (_player == null) return;
            try
            {
                if (_isPlaying == null) _isPlaying = _player.GetType().GetProperty("isPlaying");
                if (_isPlaying == null || !_isPlaying.CanWrite) throw new MissingMemberException("Player.isPlaying");
                if (!on) { _wasPlaying = (bool)_isPlaying.GetValue(_player); _isPlaying.SetValue(_player, false); }
                else _isPlaying.SetValue(_player, _wasPlaying); // remet l'état d'avant (le jeu peut l'avoir coupé lui-même)
            }
            catch (Exception e)
            {
                if (_playingWarned) return;
                _playingWarned = true;
                MelonLogger.Warning("[MP] Impossible de couper les commandes Rewired pendant la saisie : " + (e.InnerException ?? e).Message);
            }
        }

        public static void Resolve()
        {
            if (_tried) return;
            _tried = true;
            try
            {
                var reInput = AppDomain.CurrentDomain.GetAssemblies()
                    .Select(a => { try { return a.GetType("Il2CppRewired.ReInput"); } catch { return null; } })
                    .FirstOrDefault(t => t != null);
                if (reInput == null) { MelonLogger.Warning("[MP] Rewired introuvable : touche de secours du mod utilisée."); return; }

                // Joueur 1
                var players = reInput.GetProperty("players", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                var getPlayer = players?.GetType().GetMethod("GetPlayer", new[] { typeof(int) });
                _player = getPlayer?.Invoke(players, new object[] { 0 });
                _getButtonDown = _player?.GetType().GetMethod("GetButtonDown", new[] { typeof(int) });

                // Liste des actions : on parcourt les ids
                var mapping = reInput.GetProperty("mapping", BindingFlags.Public | BindingFlags.Static)?.GetValue(null);
                var getAction = mapping?.GetType().GetMethod("GetAction", new[] { typeof(int) });
                if (getAction == null || _getButtonDown == null) { MelonLogger.Warning("[MP] API Rewired inattendue : touche de secours du mod utilisée."); return; }

                var names = new System.Collections.Generic.List<string>();
                int best = -1, bestScore = 0;
                string bestName = "";
                for (int id = 0; id < 400; id++)
                {
                    object action;
                    try { action = getAction.Invoke(mapping, new object[] { id }); } catch { continue; }
                    if (action == null) continue;
                    string name = action.GetType().GetProperty("name")?.GetValue(action) as string ?? "";
                    if (name.Length == 0) continue;
                    names.Add($"{id}:{name}");
                    int score = Score(name);
                    if (score > bestScore) { bestScore = score; best = id; bestName = name; }
                }
                MelonLogger.Msg($"[MP] Actions du jeu (Rewired) : {string.Join(", ", names)}");

                if (best >= 0)
                {
                    EnterVehicleAction = best;
                    EnterVehicleName = bestName;
                    EnterVehicleKey = KeyboardKeyFor(best);
                    MelonLogger.Msg($"[MP] Touche du jeu pour monter dans un véhicule : action « {bestName} » (id {best}){(EnterVehicleKey.Length > 0 ? $", touche {EnterVehicleKey}" : "")}.");
                }
                else MelonLogger.Warning("[MP] Action « monter dans un véhicule » non trouvée : touche de secours du mod utilisée.");
            }
            catch (Exception e)
            {
                MelonLogger.Warning("[MP] Lecture des touches du jeu impossible : " + e.Message);
            }
        }

        /// <summary>Action du jeu pour monter / descendre (passager) : « Interact » en priorité.</summary>
        private static int Score(string name)
        {
            string n = name.ToLowerInvariant().Replace(" ", "").Replace("_", "");
            // Dans The Precinct, on monte dans une voiture avec « Interact » (à pied) ;
            // « ExitVehicle » n'existe que dans les commandes de conduite (inactif à pied).
            if (n == "interact") return 200;
            if (n == "exitvehicle") return 30;
            bool vehicle = n.Contains("vehicle") || n.Contains("car");
            bool enter = n.Contains("enter") || n.Contains("exit") || n.Contains("getin") || n.Contains("getout") || n.Contains("entry");
            if (vehicle && enter) return 100;
            if (n == "entervehicle" || n == "enterexitvehicle") return 100;
            if (enter) return 50;
            if (n.Contains("interact") || n == "use" || n == "action") return 20;
            return 0;
        }

        /// <summary>Nom de la touche clavier liée à l'action (pour l'afficher), si on le trouve.</summary>
        private static string KeyboardKeyFor(int actionId)
        {
            try
            {
                var controllers = _player.GetType().GetProperty("controllers")?.GetValue(_player);
                var maps = controllers?.GetType().GetProperty("maps")?.GetValue(controllers);
                var m = maps?.GetType().GetMethods().FirstOrDefault(x =>
                    x.Name == "GetFirstElementMapWithAction" && x.GetParameters().Length == 3 &&
                    x.GetParameters()[0].ParameterType.IsEnum && x.GetParameters()[1].ParameterType == typeof(int));
                if (m == null) return "";
                var keyboard = Enum.ToObject(m.GetParameters()[0].ParameterType, 0); // ControllerType.Keyboard
                var elementMap = m.Invoke(maps, new object[] { keyboard, actionId, true });
                return elementMap?.GetType().GetProperty("elementIdentifierName")?.GetValue(elementMap) as string ?? "";
            }
            catch { return ""; }
        }
    }
}
