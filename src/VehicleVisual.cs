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
    ///  1. Par type + livrée (VehicleManager.GetVehicleControllerPrefabFromType) :
    ///     marche pour les voitures de police et celles que le joueur peut prendre.
    ///  2. Repli par nom de modèle : on cherche, parmi tous les véhicules chargés par le jeu
    ///     (prefabs et voitures en réserve, même inactives), celui qui porte ce nom.
    ///     C'est ce qui donne leur vrai modèle aux voitures civiles du trafic.
    /// </summary>
    public static class VehicleVisual
    {
        public static GameObject Create(int vehicleType, int livery, string name, string prefabName = null)
        {
#if IL2CPP
            GameObject source = vehicleType > 0 ? GameApi.VehiclePrefab(vehicleType, livery) : null;
            if (source == null && !string.IsNullOrEmpty(prefabName)) source = FindByName(prefabName);
            return VisualClone.Create(source, name, keepAnimator: false);
#else
            return null;
#endif
        }

        private static readonly Regex Suffix = new Regex(@"(\s*\(Clone\))+|\s*\(\d+\)$", RegexOptions.Compiled);

        /// <summary>« CivSedan_02(Clone) (3) » -> « CivSedan_02 ».</summary>
        public static string CleanName(string n)
        {
            if (string.IsNullOrEmpty(n)) return "";
            string prev;
            do { prev = n; n = Suffix.Replace(n, "").Trim(); } while (n != prev);
            return n;
        }

        // ---------- Index des modèles par nom ----------

        private static readonly Dictionary<string, GameObject> _byName = new Dictionary<string, GameObject>();
        private static float _lastIndex = -999f;
        private static readonly HashSet<string> _missing = new HashSet<string>();

#if IL2CPP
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

            if (_missing.Add(key)) MelonLogger.Warning($"[MP] Modèle de véhicule introuvable chez le client : « {key} » (boîte grise affichée).");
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
                    string n = CleanName(g.name);
                    if (n.Length == 0) continue;
                    // On garde de préférence un objet inactif (prefab ou réserve) plutôt qu'une voiture en jeu
                    if (!_byName.TryGetValue(n, out var cur) || cur == null || (cur.activeInHierarchy && !g.activeInHierarchy))
                        _byName[n] = g;
                }
                if (_byName.Count != before)
                    MelonLogger.Msg($"[MP] Modèles de véhicules indexés : {_byName.Count}.");
            }
            catch (Exception e) { MelonLogger.Warning("[MP] Index des véhicules impossible : " + e.Message); }
        }
#endif
    }
}
