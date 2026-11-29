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
            try
            {
                var target = HarmonyLib.AccessTools.Method(typeof(Il2Cpp.UIManager), "OnApplicationFocus");
                if (target == null) { MelonLogger.Warning("[MP] UIManager.OnApplicationFocus introuvable : pause auto non bloquée."); return; }
                harmony.Patch(target, prefix: new HarmonyLib.HarmonyMethod(typeof(BackgroundRunner).GetMethod(nameof(FocusPrefix))));
                MelonLogger.Msg("[MP] Jeu en arrière-plan : patch posé.");
            }
            catch (Exception e) { MelonLogger.Warning("[MP] Patch de la pause auto impossible : " + e.Message); }
#endif
        }

        /// <summary>Harmony : false = ne pas exécuter la méthode du jeu (pas de menu pause).</summary>
        public static bool FocusPrefix(bool __0) => !(Active && !__0);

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
