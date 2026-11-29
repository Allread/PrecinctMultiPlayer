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
            if (clone != null) CopyBodyBox(source, clone);
            return clone;
#else
            return null;
#endif
        }

        /// <summary>
        /// Boîte de collision de la carrosserie, reprise de la vraie voiture (désactivée : c'est à
        /// l'appelant de l'activer). Bien plus juste que la boîte englobante des rendus, qui
        /// compte aussi les phares, ombres et effets (d'où des chocs « à distance »).
        /// </summary>
        private static void CopyBodyBox(GameObject source, GameObject clone)
        {
            try
            {
                BoxCollider best = null;
                foreach (var b in source.GetComponents<BoxCollider>())
                    if (b != null && !b.isTrigger && (best == null || b.size.sqrMagnitude < best.size.sqrMagnitude)) best = b;
                if (best == null) return;
                var box = clone.AddComponent<BoxCollider>();
                box.center = best.center;
                box.size = best.size;
                box.enabled = false;
            }
            catch { }
        }

        private static bool HasVisibleMesh(GameObject go)
        {
            foreach (var r in go.GetComponentsInChildren<Renderer>(false))
                if (r != null && r.enabled) return true;
            return false;
        }

        // ---------- Peinture ----------
        //
        // Format envoyé : « @2,0,5|#mmmmmmmmppppppppRRGGBBAA,... »
        //  - @... : variante choisie par zone (système de peintures aléatoires du jeu) ;
        //  - #... : couleurs RÉELLEMENT affichées sur les carrosseries, par matériau et propriété.
        // La 2e partie suffit seule : les variantes ne servent que si le jeu change aussi le matériau.
        // (v0.8.4 n'envoyait que la variante : sur les copies, le jeu n'applique pas les couleurs.)

#if IL2CPP
        private static readonly Dictionary<IntPtr, (string paint, float time)> _paintCache = new Dictionary<IntPtr, (string, float)>();

        /// <summary>Hôte : peinture actuelle d'une voiture ("" si inconnue). Mise en cache 10 s.</summary>
        public static string PaintIdOf(Il2Cpp.VehicleController vc)
        {
            if (vc == null) return "";
            float now = Time.unscaledTime;
            if (_paintCache.TryGetValue(vc.Pointer, out var c) && now - c.time < 10f) return c.paint;
            if (_paintCache.Count > 400) _paintCache.Clear();

            string variants = "";
            try
            {
                var rms = vc.FindRandomMaterialSwap();
                var v = rms != null ? rms.GetCurrentMaterialSwapConfig()?._variants : null;
                if (v != null && v.Count > 0)
                {
                    var sb = new System.Text.StringBuilder("@");
                    for (int i = 0; i < v.Count; i++) { if (i > 0) sb.Append(','); sb.Append(v[i]); }
                    variants = sb.ToString();
                }
            }
            catch { }
            string colors = "";
            try { colors = UpdaterColorsOf(vc.gameObject); } catch (Exception e) { WarnOnce("lecture des couleurs", e); }

            string paint = colors.Length > 0 ? (variants.Length > 0 ? variants + "|" + colors : colors) : variants;
            _paintCache[vc.Pointer] = (paint, now);
            return paint;
        }

        // Le jeu peint les voitures avec son composant MaterialPropertyBlockUpdater : une liste de
        // propriétés (couleur de peinture, reflet, feux...) appliquées aux rendus de la voiture.
        // L'hôte envoie les couleurs qui diffèrent de leur valeur par défaut : « %index:RRGGBBAA,... ».
        // Le client retrouve l'identifiant shader de chaque index sur une vraie voiture de sa scène
        // et applique les couleurs directement sur les rendus de la copie.
        private static MaterialPropertyBlock _mpb;
        private static Type _colorPropType;
        private static System.Reflection.PropertyInfo _colorValueProp, _colorDefaultProp;
        private static int[] _shaderIds;
        private static float _nextIdsTry;

        private static bool EnsureColorPropType()
        {
            if (_colorPropType != null) return true;
            foreach (var t in typeof(Il2Cpp.MaterialPropertyBlockUpdater).Assembly.GetTypes())
            {
                if (t.Name != "MaterialColorProperty") continue;
                _colorPropType = t;
                _colorValueProp = t.GetProperty("_colorValue");
                _colorDefaultProp = t.GetProperty("_defaultValue");
                break;
            }
            return _colorPropType != null && _colorValueProp != null;
        }

        /// <summary>Hôte : couleurs modifiées par le jeu sur cette voiture.</summary>
        private static string UpdaterColorsOf(GameObject car)
        {
            var u = car.GetComponentInChildren<Il2Cpp.MaterialPropertyBlockUpdater>(true);
            if (u == null || !EnsureColorPropType()) return "";
            var list = u._materialProperties;
            if (list == null) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < list.Count && i < 64; i++)
            {
                var p = list[i];
                if (p == null || p.GetIl2CppType().Name != "MaterialColorProperty") continue;
                object cp = Activator.CreateInstance(_colorPropType, p.Pointer);
                Color v = (Color)_colorValueProp.GetValue(cp);
                if (_colorDefaultProp != null && (Color)_colorDefaultProp.GetValue(cp) == v) continue;
                sb.Append(sb.Length == 0 ? "%" : ",").Append(i).Append(':').Append(Hex(v));
            }
            return sb.ToString();
        }

        /// <summary>Client : identifiants shader des propriétés, lus sur une vraie voiture déjà préparée par le jeu.</summary>
        private static int[] ShaderIds()
        {
            if (_shaderIds != null || Time.unscaledTime < _nextIdsTry) return _shaderIds;
            _nextIdsTry = Time.unscaledTime + 5f;
            try
            {
                foreach (var u in Resources.FindObjectsOfTypeAll<Il2Cpp.MaterialPropertyBlockUpdater>())
                {
                    if (u == null || !u.gameObject.scene.IsValid() || u.gameObject.name.StartsWith("MP_")) continue;
                    var list = u._materialProperties;
                    if (list == null || list.Count == 0) continue;
                    var ids = new int[list.Count];
                    for (int i = 0; i < list.Count; i++) ids[i] = list[i] != null ? list[i]._shaderPropertyID : 0;
                    _shaderIds = ids;
                    MelonLogger.Msg($"[MP] Peinture : {ids.Length} propriété(s) de couleur repérées sur {CleanName(u.gameObject.name)}");
                    break;
                }
            }
            catch (Exception e) { WarnOnce("propriétés de peinture", e); }
            return _shaderIds;
        }

        /// <summary>Client : applique « %index:RRGGBBAA,... » sur tous les rendus de la copie.</summary>
        private static int ApplyUpdaterColors(GameObject car, string part)
        {
            var ids = ShaderIds();
            if (ids == null) return -1;
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            var entries = new List<(int id, Color col)>();
            foreach (var e in part.TrimStart('%').Split(','))
            {
                int k = e.IndexOf(':');
                if (k <= 0 || e.Length - k - 1 != 8) continue;
                if (!int.TryParse(e.Substring(0, k), out int idx) || idx < 0 || idx >= ids.Length || ids[idx] == 0) continue;
                try { entries.Add((ids[idx], FromHex(e.Substring(k + 1)))); } catch { }
            }
            if (entries.Count == 0) return 0;
            int n = 0;
            foreach (var r in car.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                foreach (var en in entries) _mpb.SetColor(en.id, en.col);
                r.SetPropertyBlock(_mpb);
                n++;
            }
            return n;
        }

        private static string CleanMatName(string n) => (n ?? "").Replace(" (Instance)", "").Trim();

        private static uint Fnv(string s)
        {
            uint h = 2166136261;
            foreach (char ch in s) { h ^= ch; h *= 16777619; }
            return h;
        }

        private static string Hex(Color c)
        {
            byte B(float f) => (byte)Mathf.Clamp(Mathf.RoundToInt(f * 255f), 0, 255);
            return B(c.r).ToString("x2") + B(c.g).ToString("x2") + B(c.b).ToString("x2") + B(c.a).ToString("x2");
        }

        private static Color FromHex(string h) => new Color(
            Convert.ToByte(h.Substring(0, 2), 16) / 255f, Convert.ToByte(h.Substring(2, 2), 16) / 255f,
            Convert.ToByte(h.Substring(4, 2), 16) / 255f, Convert.ToByte(h.Substring(6, 2), 16) / 255f);

        private static readonly HashSet<string> _warnedOnce = new HashSet<string>();
        private static void WarnOnce(string what, Exception e)
        {
            if (_warnedOnce.Add(what)) MelonLogger.Warning($"[MP] Peinture ({what}) : {e.Message}");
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
            string variants = "", colors = "";
            foreach (var part in paintId.Split('|'))
            {
                if (part.StartsWith("%") || part.StartsWith("#")) colors = part;
                else if (part.StartsWith("@")) variants = part;
                else if (part.Length > 0) variants = part; // ancien identifiant
            }

            // 1) Variantes (matériaux), si le modèle en a
            if (variants.Length > 0)
            {
                try
                {
                    var rms = car.GetComponentInChildren<Il2Cpp.RandomMaterialSwap>(true);
                    if (rms != null)
                    {
                        if (variants[0] == '@') ApplyVariants(car, rms, variants);
                        else if (!rms.DoMaterialSwapToColourWithID(variants)) { rms.Setup(); rms.DoMaterialSwapToColourWithID(variants); }
                    }
                }
                catch (Exception e) { WarnOnce("variantes", e); }
            }

            // 2) Couleurs réelles : appliquées en dernier, elles priment
            if (colors.Length > 0)
            {
                try
                {
                    if (colors[0] != '%') return true; // ancien format (v0.8.5) : ignoré
                    int n = ApplyUpdaterColors(car, colors);
                    if (n < 0) return false; // pas encore de voiture de référence : on réessaiera
                    if (_paintLogs < 5) { _paintLogs++; MelonLogger.Msg($"[MP] Peinture appliquée : {CleanName(car.name)} ({n} rendu(s)) {paintId}"); }
                }
                catch (Exception e) { WarnOnce("couleurs", e); }
            }
            return true;
#else
            return true;
#endif
        }
        private static int _paintLogs;

#if IL2CPP
        /// <summary>Applique « @a,b,c » : la variante de chaque zone, comme sur la voiture d'origine.</summary>
        private static void ApplyVariants(GameObject car, Il2Cpp.RandomMaterialSwap rms, string paintId)
        {
            var parts = paintId.Substring(1).Split(',');
            try { rms.Setup(); } catch { }
            var cfg = rms.GetCurrentMaterialSwapConfig() ?? rms.GetNewMaterialSwapWithRandomVariation(false);
            if (cfg == null) return;
            if (cfg._variants == null) cfg._variants = new Il2CppSystem.Collections.Generic.List<int>();
            cfg._variants.Clear();
            foreach (var p in parts) cfg._variants.Add(int.TryParse(p, out int n) ? n : 0);
            rms.ApplySwap(cfg);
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
