#if IL2CPP
using System;
using HarmonyLib;
using Il2Cpp;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrecinctMP
{
    /// <summary>
    /// Client connecté : coupe la génération de crimes et d'appels locaux, pour
    /// ne voir que ceux de l'hôte. Patchs Harmony posés une fois au démarrage,
    /// actifs uniquement quand <see cref="Active"/> est vrai.
    /// Chaque patch est posé séparément : si une mise à jour du jeu renomme une
    /// méthode, les autres continuent de fonctionner.
    /// </summary>
    public static class CrimeSuppression
    {
        public static bool Active { get; private set; }
        private static int _installed;

        private static readonly string[] SkipMethods =
        {
            nameof(AmbientCrimeManager.CheckAndTriggerNewAmbientCrimeIfAppropriate),
            nameof(AmbientCrimeManager.CheckNewDispatchCallouts),
            nameof(AmbientCrimeManager.CheckNewAmbientCallouts),
        };

        private static readonly string[] FalseMethods =
        {
            nameof(CalloutManager.CanTriggerDispatchCallouts),
            nameof(CalloutManager.CanTriggerNonStoryCallouts),
            nameof(CalloutManager.CanTriggerTrafficCollisionCrimes),
            nameof(CalloutManager.CanTriggerDynamicAmbientCrime),
        };

        public static void Install(HarmonyLib.Harmony harmony)
        {
            var skip = new HarmonyMethod(typeof(CrimeSuppression).GetMethod(nameof(SkipPrefix)));
            var no = new HarmonyMethod(typeof(CrimeSuppression).GetMethod(nameof(FalsePostfix)));

            foreach (var m in SkipMethods) Patch(harmony, typeof(AmbientCrimeManager), m, prefix: skip);
            foreach (var m in FalseMethods) Patch(harmony, typeof(CalloutManager), m, postfix: no);

            MelonLogger.Msg($"[MP] Client crime blocking: {_installed}/{SkipMethods.Length + FalseMethods.Length} patches applied.");
        }

        private static void Patch(HarmonyLib.Harmony h, Type type, string method, HarmonyMethod prefix = null, HarmonyMethod postfix = null)
        {
            try
            {
                var target = AccessTools.Method(type, method);
                if (target == null) { MelonLogger.Warning($"[MP] Method not found: {type.Name}.{method}"); return; }
                h.Patch(target, prefix, postfix);
                _installed++;
            }
            catch (Exception e)
            {
                MelonLogger.Warning($"[MP] Patch {type.Name}.{method} failed: {e.Message}");
            }
        }

        // Harmony : renvoyer false dans un prefix = ne pas exécuter la méthode du jeu
        public static bool SkipPrefix() => !Active;

        public static void FalsePostfix(ref bool __result)
        {
            if (Active) __result = false;
        }

        /// <summary>Active/désactive le blocage. À l'activation, efface les crimes locaux déjà en cours.</summary>
        public static void SetActive(bool active)
        {
            if (Active == active) return;
            Active = active;
            if (!active) { MelonLogger.Msg("[MP] Local crimes re-enabled."); return; }

            MelonLogger.Msg("[MP] Local crimes off: only the host's count.");
            ClearLocalCrimes();
        }

        // Noms possibles de la méthode de nettoyage, selon la version du jeu.
        // Appel par réflexion : si une mise à jour la renomme, on ne plante pas
        // (un appel direct ferait échouer SetActive entier à chaque frame).
        private static readonly string[] ClearMethods =
        {
            "CancelAndClearAmbientCrimes", "CancelAndClearAllAmbientCrimes", "ClearAmbientCrimes",
            "CancelAllAmbientCrimes", "ClearAllAmbientCrimes", "CancelAmbientCrimes",
        };
        private static System.Reflection.MethodInfo _clearMethod;
        private static bool _clearSearched;

        private static void ClearLocalCrimes()
        {
            try
            {
                if (!_clearSearched)
                {
                    _clearSearched = true;
                    foreach (var name in ClearMethods)
                    {
                        var m = AccessTools.Method(typeof(AmbientCrimeManager), name, Type.EmptyTypes);
                        if (m != null) { _clearMethod = m; break; }
                    }
                    if (_clearMethod == null)
                    {
                        foreach (var m in AccessTools.GetDeclaredMethods(typeof(AmbientCrimeManager)))
                        {
                            if (m.IsStatic || m.GetParameters().Length != 0 || m.ReturnType != typeof(void)) continue;
                            if (m.Name.Contains("Clear") && m.Name.Contains("Crime")) { _clearMethod = m; break; }
                        }
                    }
                    MelonLogger.Msg(_clearMethod != null
                        ? $"[MP] Local crime cleanup: {_clearMethod.Name}()"
                        : "[MP] Local crime cleanup: no method found, existing local crimes stay until they end.");
                }
                if (_clearMethod == null) return;
                var mgr = Object.FindObjectOfType<AmbientCrimeManager>();
                if (mgr != null) _clearMethod.Invoke(mgr, null);
            }
            catch (Exception e) { MelonLogger.Warning("[MP] Local crime cleanup failed: " + (e.InnerException ?? e).Message); }
        }
    }
}
#endif
