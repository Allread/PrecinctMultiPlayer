using System;
using MelonLoader;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Empêche le jeu de se mettre en pause quand sa fenêtre n'est plus au premier plan,
    /// pendant une session multijoueur (indispensable pour tester à 2 fenêtres sur un PC,
    /// et pour ne pas figer son personnage chez les autres après un Alt+Tab).
    ///  1. Unity : Application.runInBackground = true (le jeu continue de tourner).
    ///  2. Le jeu : UIManager.OnApplicationFocus(false) ouvre le menu pause ;
    ///     un patch ignore cette perte de focus tant que l'option est active.
    /// Hors session, le comportement normal du jeu revient.
    /// </summary>
    public static class BackgroundRunner
    {
        public static bool Active { get; private set; }
        private static bool _originalRunInBackground;
        private static bool _saved;

        public static void Install(HarmonyLib.Harmony harmony)
        {
#if IL2CPP
            int ok = 0;
            // 1. Le jeu demande « puis-je me mettre en pause quand le focus est perdu ? » -> non
            ok += Patch(harmony, typeof(Il2Cpp.UIManager), "CanPauseOnApplicationLoseFocus", postfix: nameof(CanPausePostfix));
            // 2. Notification de perte de focus (jeu et menus) -> ignorée
            ok += Patch(harmony, typeof(Il2Cpp.UIManager), "OnApplicationFocus", prefix: nameof(FocusPrefix));
            ok += Patch(harmony, typeof(Il2Cpp.FrontendMenuController), "OnApplicationFocus", prefix: nameof(FocusPrefix));
            MelonLogger.Msg($"[MP] Jeu en arrière-plan : {ok}/3 patchs posés.");
#endif
        }

        private static int Patch(HarmonyLib.Harmony h, Type type, string method, string prefix = null, string postfix = null)
        {
            try
            {
                var target = HarmonyLib.AccessTools.Method(type, method);
                if (target == null) { MelonLogger.Warning($"[MP] {type.Name}.{method} introuvable."); return 0; }
                h.Patch(target,
                    prefix: prefix != null ? new HarmonyLib.HarmonyMethod(typeof(BackgroundRunner).GetMethod(prefix)) : null,
                    postfix: postfix != null ? new HarmonyLib.HarmonyMethod(typeof(BackgroundRunner).GetMethod(postfix)) : null);
                return 1;
            }
            catch (Exception e)
            {
                MelonLogger.Warning($"[MP] Patch {type.Name}.{method} impossible : {e.Message}");
                return 0;
            }
        }

        /// <summary>Harmony : pendant une session, le jeu n'a jamais le droit de se mettre en pause sur perte de focus.</summary>
        public static void CanPausePostfix(ref bool __result)
        {
            if (Active) __result = false;
        }

        /// <summary>Harmony : false = ne pas exécuter la méthode du jeu (pas de menu pause).</summary>
        public static bool FocusPrefix(bool __0) => !(Active && !__0);

        // ---------- Diagnostic + filet de sécurité ----------
#if IL2CPP
        private static Il2Cpp.UIManager _ui;
        private static float _lastPauseLog = -100f;
#endif
        private static bool _lastFocused = true;
        private static float _nextCheck;

        /// <summary>
        /// À chaque changement de focus : écrit dans le log l'état réel (option active ?
        /// runInBackground ? pause du jeu ? vitesse du temps ?). Et si, malgré les patchs,
        /// le jeu s'est mis en pause à cause du focus pendant une session, on referme la pause.
        /// </summary>
        public static void Tick(bool sessionActive)
        {
            bool focused;
            try { focused = Application.isFocused; } catch { return; }

            if (focused != _lastFocused)
            {
                _lastFocused = focused;
                MelonLogger.Msg($"[MP] Focus {(focused ? "retrouvé" : "perdu")} : session={sessionActive}, option={Active}, " +
                                $"runInBackground={Application.runInBackground}, timeScale={Time.timeScale:0.##}{PauseState()}");
            }

#if IL2CPP
            if (!Active || Time.unscaledTime < _nextCheck) return;
            _nextCheck = Time.unscaledTime + 0.25f;
            try
            {
                if (_ui == null) _ui = UnityEngine.Object.FindObjectOfType<Il2Cpp.UIManager>();
                if (_ui != null && _ui.IsPausedBecauseApplicationFocusLost())
                {
                    _ui.ShowPauseScreen(false);
                    if (Time.unscaledTime - _lastPauseLog > 10f)
                    {
                        _lastPauseLog = Time.unscaledTime;
                        MelonLogger.Msg("[MP] Pause due à la perte de focus refermée (session en cours).");
                    }
                }
                if (!Application.runInBackground) Application.runInBackground = true; // le jeu l'a peut-être remis
            }
            catch (Exception e)
            {
                if (!_tickWarned) { _tickWarned = true; MelonLogger.Warning("[MP] Filet anti-pause : " + e.Message); }
            }
#endif
        }
        private static bool _tickWarned;

        private static string PauseState()
        {
#if IL2CPP
            try
            {
                if (_ui == null) _ui = UnityEngine.Object.FindObjectOfType<Il2Cpp.UIManager>();
                if (_ui != null) return $", pauseFocusJeu={_ui.IsPausedBecauseApplicationFocusLost()}, peutPauser={_ui.CanPauseOnApplicationLoseFocus()}";
            }
            catch { }
#endif
            return "";
        }

        /// <summary>À appeler à chaque image : actif pendant une session si l'option est cochée.</summary>
        public static void Update(bool wanted)
        {
            if (wanted == Active) return;
            Active = wanted;
            try
            {
                if (wanted)
                {
                    if (!_saved) { _originalRunInBackground = Application.runInBackground; _saved = true; }
                    Application.runInBackground = true;
                    MelonLogger.Msg("[MP] Le jeu continue de tourner quand sa fenêtre est en arrière-plan.");
                }
                else if (_saved)
                {
                    Application.runInBackground = _originalRunInBackground;
                }
            }
            catch (Exception e) { MelonLogger.Warning("[MP] runInBackground impossible : " + e.Message); }
        }
    }
}
