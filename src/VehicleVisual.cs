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
            try { colors = ColorsOf(vc.gameObject); } catch (Exception e) { WarnOnce("lecture des couleurs", e); }

            string paint = colors.Length > 0 ? (variants.Length > 0 ? variants + "|" + colors : colors) : variants;
            _paintCache[vc.Pointer] = (paint, now);
            return paint;
        }

        private const int MaxColorEntries = 6;
        private static MaterialPropertyBlock _mpb;
        private static readonly Dictionary<int, List<string>> _shaderColorProps = new Dictionary<int, List<string>>();
        private static readonly string[] CommonColorNames =
        {
            "_Color", "_BaseColor", "_AlbedoColor", "_AlbedoColour", "_PaintColor", "_PaintColour", "_MainColor",
            "_Colour", "_FresnelColor", "_FresnelColour", "_TintColor", "_SecondaryColor", "_SecondaryColour",
            "_Color2", "_StripeColor", "_StripeColour",
        };

        /// <summary>Hôte : couleurs des matériaux de carrosserie (bloc de propriétés, sinon matériau).</summary>
        private static string ColorsOf(GameObject car)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            var done = new HashSet<string>();
            var sb = new System.Text.StringBuilder();
            int count = 0;
            foreach (var r in car.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                var m = r.sharedMaterial;
                if (m == null || !IsPaint(m)) continue;
                string mat = CleanMatName(m.name);
                r.GetPropertyBlock(_mpb);
                foreach (var prop in ColorPropsOf(m))
                {
                    if (count >= MaxColorEntries) break;
                    if (!done.Add(mat + "/" + prop)) continue;
                    int id = Shader.PropertyToID(prop);
                    Color col;
                    if (_mpb.HasColor(id)) col = _mpb.GetColor(id);
                    else if (_mpb.HasVector(id)) col = _mpb.GetVector(id);
                    else col = m.GetColor(id);
                    sb.Append(sb.Length == 0 ? "#" : ",");
                    sb.Append(Fnv(mat).ToString("x8")).Append(Fnv(prop).ToString("x8")).Append(Hex(col));
                    count++;
                }
            }
            if (count == 0 && _noPaintLogged.Add(CleanName(car.name)) && _noPaintLogged.Count <= 5)
                MelonLogger.Msg($"[MP] Peinture : aucune carrosserie détectée sur {CleanName(car.name)}");
            return sb.ToString();
        }
        private static readonly HashSet<string> _noPaintLogged = new HashSet<string>();

        /// <summary>Client : applique les couleurs « #... » sur les carrosseries de la copie.</summary>
        private static int ApplyColors(GameObject car, string part)
        {
            if (_mpb == null) _mpb = new MaterialPropertyBlock();
            var entries = new List<(uint mat, uint prop, Color col)>();
            foreach (var e in part.TrimStart('#').Split(','))
            {
                if (e.Length != 24) continue;
                try
                {
                    entries.Add((Convert.ToUInt32(e.Substring(0, 8), 16), Convert.ToUInt32(e.Substring(8, 8), 16), FromHex(e.Substring(16, 8))));
                }
                catch { }
            }
            if (entries.Count == 0) return 0;

            int applied = 0;
            foreach (var r in car.GetComponentsInChildren<Renderer>(true))
            {
                if (r == null) continue;
                var m = r.sharedMaterial;
                if (m == null || !IsPaint(m)) continue;
                uint mat = Fnv(CleanMatName(m.name));
                bool any = false;
                r.GetPropertyBlock(_mpb);
                foreach (var prop in ColorPropsOf(m))
                {
                    uint ph = Fnv(prop);
                    foreach (var en in entries)
                    {
                        if (en.mat != mat || en.prop != ph) continue;
                        _mpb.SetColor(Shader.PropertyToID(prop), en.col);
                        any = true;
                    }
                }
                if (any) { r.SetPropertyBlock(_mpb); applied++; }
            }
            return applied;
        }

        private static bool IsPaint(Material m)
        {
            try { return Il2Cpp.MaterialPropertyBlockUpdater.IsCarPaintShader(m); }
            catch
            {
                try { return m.shader != null && m.shader.name.ToLowerInvariant().Contains("paint"); } catch { return false; }
            }
        }

        /// <summary>Propriétés de couleur du shader (liste du shader, sinon noms courants présents).</summary>
        private static List<string> ColorPropsOf(Material m)
        {
            var sh = m.shader;
            int key = sh != null ? sh.GetInstanceID() : 0;
            if (_shaderColorProps.TryGetValue(key, out var list)) return list;
            list = new List<string>();
            try
            {
                int n = sh.GetPropertyCount();
                for (int i = 0; i < n; i++)
                    if (sh.GetPropertyType(i) == UnityEngine.Rendering.ShaderPropertyType.Color) list.Add(sh.GetPropertyName(i));
            }
            catch
            {
                list.Clear();
                foreach (var name in CommonColorNames) if (m.HasProperty(name)) list.Add(name);
            }
            _shaderColorProps[key] = list;
            return list;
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
                if (part.StartsWith("#")) colors = part;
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
                    int n = ApplyColors(car, colors);
                    if (_paintLogs < 5) { _paintLogs++; MelonLogger.Msg($"[MP] Peinture appliquée : {CleanName(car.name)} ({n} pièce(s)) {paintId}"); }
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
