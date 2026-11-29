using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrecinctMP
{
    /// <summary>
    /// Voiture vue chez un autre joueur : copie visuelle d'une voiture du jeu.
    ///  1. Par nom de modèle : on copie une vraie voiture déjà assemblée par le jeu
    ///     (en réserve ou en circulation), qui a sa carrosserie complète.
    ///  2. Repli par type + livrée (prefab de référence du jeu).
    ///  3. Peinture : le composant RandomMaterialSwap du jeu est conservé sur la copie,
    ///     et on lui demande d'appliquer la peinture de l'original (son identifiant).
    /// </summary>
    public static class VehicleVisual
    {
        /// <summary>Composants du jeu gardés sur la copie pour pouvoir repeindre la voiture.</summary>
        private static readonly string[] PaintComponents = { "RandomMaterialSwap", "MaterialPropertyBlockUpdater" };

        public static GameObject Create(int vehicleType, int livery, string name, string prefabName = null)
        {
#if IL2CPP
            GameObject source = !string.IsNullOrEmpty(prefabName) ? FindByName(prefabName) : null;
            if (source == null && vehicleType > 0) source = GameApi.VehiclePrefab(vehicleType, livery);
            var clone = VisualClone.Create(source, name, keepAnimator: false, keepTypeNames: PaintComponents);
            if (clone != null && !HasVisibleMesh(clone))
            {
                // Modèle de référence vide (carrosserie assemblée au moment du spawn) :
                // on préfère garder la boîte de repli, au moins elle est visible.
                MelonLogger.Warning($"[MP] Copie sans carrosserie pour « {prefabName} » (type {vehicleType}) : boîte affichée.");
                Object.Destroy(clone);
                return null;
            }
            return clone;
#else
            return null;
#endif
        }

        private static bool HasVisibleMesh(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(false))
                if (r != null && r.enabled) return true;
            return false;
        }

        // ---------- Peinture ----------

#if IL2CPP
        /// <summary>Hôte : identifiant de la peinture actuelle d'une voiture ("" si aucune variante).</summary>
        public static string PaintIdOf(Il2Cpp.VehicleController vc)
        {
            // Peinture complète : une variante par zone (carrosserie, bandes, toit...).
            // Format « @2,0,5 ». L'ancien identifiant ne donnait qu'une seule zone
            // (d'où une voiture blanche à bandes bleues devenue toute bleue chez l'autre).
            try
            {
                var rms = vc.FindRandomMaterialSwap();
                var v = rms != null ? rms.GetCurrentMaterialSwapConfig()?._variants : null;
                if (v != null && v.Count > 0)
                {
                    var sb = new System.Text.StringBuilder("@");
                    for (int i = 0; i < v.Count; i++) { if (i > 0) sb.Append(','); sb.Append(v[i]); }
                    return sb.ToString();
                }
            }
            catch { }
            try
            {
                var rms = vc.FindRandomMaterialSwap();
                var desc = rms != null ? rms._lastDescriptionSet : null;
                return desc != null ? (desc._descriptionID ?? "") : "";
            }
            catch { return ""; }
        }
#endif

        /// <summary>
        /// Client : applique la peinture sur une copie. Renvoie vrai si c'est fait (ou rien à faire).
        /// À rappeler tant que ça renvoie faux (le composant peut avoir besoin d'une image pour s'initialiser).
        /// </summary>
        public static bool ApplyPaint(GameObject car, string paintId)
        {
            if (car == null || string.IsNullOrEmpty(paintId)) return true;
#if IL2CPP
            try
            {
                var rms = car.GetComponentInChildren<Il2Cpp.RandomMaterialSwap>(true);
                if (rms == null) return true; // pas de variantes de peinture pour ce modèle
                if (paintId[0] == '@') return ApplyVariants(car, rms, paintId);
                if (rms.DoMaterialSwapToColourWithID(paintId)) return true;
                rms.Setup();
                return rms.DoMaterialSwapToColourWithID(paintId);
            }
            catch (Exception e)
            {
                if (_paintWarned.Add(paintId)) MelonLogger.Warning($"[MP] Peinture « {paintId} » impossible : {e.Message}");
                return true; // on n'insiste pas
            }
#else
            return true;
#endif
        }
        private static readonly HashSet<string> _paintWarned = new HashSet<string>();
        private static int _paintLogs;

#if IL2CPP
        /// <summary>Applique « @a,b,c » : la variante de chaque zone, comme sur la voiture d'origine.</summary>
        private static bool ApplyVariants(GameObject car, Il2Cpp.RandomMaterialSwap rms, string paintId)
        {
            var parts = paintId.Substring(1).Split(',');
            var mpb = car.GetComponentInChildren<Il2Cpp.MaterialPropertyBlockUpdater>(true);
            // La copie n'a pas été « initialisée » par le jeu : on prépare ses composants
            try { mpb?.Setup(); } catch { }
            try { rms.Setup(); } catch { }

            var cfg = rms.GetCurrentMaterialSwapConfig() ?? rms.GetNewMaterialSwapWithRandomVariation(false);
            if (cfg == null) return false;
            if (cfg._variants == null) cfg._variants = new Il2CppSystem.Collections.Generic.List<int>();
            cfg._variants.Clear();
            foreach (var p in parts) cfg._variants.Add(int.TryParse(p, out int n) ? n : 0);
            rms.ApplySwap(cfg);
            try { mpb?.ApplyAllChanges(); } catch { }

            if (_paintLogs < 3) { _paintLogs++; MelonLogger.Msg($"[MP] Peinture appliquée : {CleanName(car.name)} {paintId}"); }
            return true;
        }
#endif

        // ---------- Noms de modèles ----------

        private static readonly Regex Suffix = new Regex(@"(\s*\(Clone\))+|\s*\(\d+\)$", RegexOptions.Compiled);

        /// <summary>« CivSedan_02(Clone) (3) » -> « CivSedan_02 ».</summary>
        public static string CleanName(string n)
        {
            if (string.IsNullOrEmpty(n)) return "";
            string prev;
            do { prev = n; n = Suffix.Replace(n, "").Trim(); } while (n != prev);
            return n;
        }

        private static readonly Dictionary<string, GameObject> _byName = new Dictionary<string, GameObject>();
        private static float _lastIndex = -999f;
        private static readonly HashSet<string> _missing = new HashSet<string>();

#if IL2CPP
        public static string PrefabNameOf(Il2Cpp.VehicleController vc)
        {
            try { return CleanName(vc.gameObject.name); } catch { return ""; }
        }

        private static GameObject FindByName(string prefabName)
        {
            string key = CleanName(prefabName);
            if (_byName.TryGetValue(key, out var go) && go != null) return go;

            // Index (re)construit au plus toutes les 15 s : l'opération parcourt tous les objets chargés
            if (Time.unscaledTime - _lastIndex > 15f)
            {
                _lastIndex = Time.unscaledTime;
                BuildIndex();
                if (_byName.TryGetValue(key, out go) && go != null) return go;
            }

            if (_missing.Add(key)) MelonLogger.Warning($"[MP] Modèle de véhicule introuvable par son nom : « {key} ».");
            return null;
        }

        private static void BuildIndex()
        {
            try
            {
                int before = _byName.Count;
                foreach (var vc in Resources.FindObjectsOfTypeAll<Il2Cpp.VehicleController>())
                {
                    if (vc == null) continue;
                    var g = vc.gameObject;
                    // Uniquement des voitures de la scène (assemblées), pas les prefabs bruts
                    if (!g.scene.IsValid()) continue;
                    string n = CleanName(g.name);
                    if (n.Length == 0) continue;
                    if (!_byName.TryGetValue(n, out var cur) || cur == null) _byName[n] = g;
                }
                if (_byName.Count != before) MelonLogger.Msg($"[MP] Modèles de véhicules indexés : {_byName.Count}.");
            }
            catch (Exception e) { MelonLogger.Warning("[MP] Index des véhicules impossible : " + e.Message); }
        }
#endif
    }
}
