using System;
using System.Collections.Generic;
using System.Text;
using MelonLoader;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PrecinctMP
{
    /// <summary>Apparence d'un policier : tenue, couvre-chef, lunettes (valeurs des enums du jeu).</summary>
    public struct Look : IEquatable<Look>
    {
        public byte Clothes;   // Il2Cpp.CharacterModelManager.ModelSwapType
        public byte Hat;       // Il2Cpp.CustomisationManager.HatCustomisation
        public byte Glasses;   // Il2Cpp.CustomisationManager.GlassesCustomisation

        public bool Equals(Look o) => Clothes == o.Clothes && Hat == o.Hat && Glasses == o.Glasses;
        public override bool Equals(object o) => o is Look l && Equals(l);
        public override int GetHashCode() => Clothes | (Hat << 8) | (Glasses << 16);
        public override string ToString() => $"{Appearance.ClothesName(Clothes)} / {Appearance.HatName(Hat)} / {Appearance.GlassesName(Glasses)}";
    }

    /// <summary>
    /// Lecture, application et copie de l'apparence du joueur, via les systèmes du jeu :
    ///  - CharacterModelManager : la tenue réellement portée (modèle 3D actif) ;
    ///  - CustomisationManager : les choix du vestiaire (tenue, couvre-chef, lunettes).
    /// </summary>
    public static class Appearance
    {
#if IL2CPP
        private static Il2Cpp.CustomisationManager _custom;
        private static bool _warned;
        private static float _nextFind;

        private static Il2Cpp.CustomisationManager Custom()
        {
            if (_custom == null && Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 5f; // recherche coûteuse : pas à chaque image
                try { _custom = Object.FindObjectOfType<Il2Cpp.CustomisationManager>(); } catch { }
            }
            return _custom;
        }

        private static Il2Cpp.CharacterModelManager ModelManager()
        {
            var go = GameApi.PlayerObject();
            if (go == null) return null;
            var mm = go.GetComponentInChildren<Il2Cpp.CharacterModelManager>(true);
            return mm != null ? mm : go.GetComponentInParent<Il2Cpp.CharacterModelManager>();
        }

        /// <summary>Apparence actuelle du joueur local.</summary>
        public static bool TryReadLocal(out Look look)
        {
            look = default;
            try
            {
                var mm = ModelManager();
                var cm = Custom();
                if (mm == null) return false;
                look.Clothes = (byte)mm.GetCurrentModelSwapType();
                if (cm != null)
                {
                    look.Hat = (byte)cm.GetSelectedHatCustomisation();
                    look.Glasses = (byte)cm.GetSelectedGlassesCustomisation();
                }
                return true;
            }
            catch (Exception e) { Warn("lecture de l'apparence", e); return false; }
        }

        /// <summary>
        /// Applique un choix au joueur local avec le vestiaire du jeu.
        /// preview = true : aperçu seulement (rien n'est enregistré) ;
        /// preview = false : choix gardé dans la sauvegarde, comme au vestiaire du commissariat.
        /// Repli : bascule directe du modèle si la tenue n'a pas changé.
        /// </summary>
        public static void ApplyLocal(Look look, bool preview)
        {
            try
            {
                var cm = Custom();
                if (cm != null)
                {
                    cm.SetSelectedClothesCustomisation((Il2Cpp.CharacterModelManager.ModelSwapType)look.Clothes, preview, true);
                    cm.SetSelectedHatCustomisation((Il2Cpp.CustomisationManager.HatCustomisation)look.Hat, preview);
                    cm.SetSelectedGlassesCustomisation((Il2Cpp.CustomisationManager.GlassesCustomisation)look.Glasses, preview);
                    if (!preview) cm.ApplyClothingCustomisations();
                }
                var mm = ModelManager();
                if (mm != null && look.Clothes != 0 && (byte)mm.GetCurrentModelSwapType() != look.Clothes)
                {
                    mm.SwitchToModel((Il2Cpp.CharacterModelManager.ModelSwapType)look.Clothes, true);
                    if (!_switchLogged)
                    {
                        _switchLogged = true;
                        MelonLogger.Msg("[MP] Garde-robe : tenue appliquée par bascule directe du modèle");
                    }
                }
            }
            catch (Exception e) { Warn("application de l'apparence", e); }
        }
        private static bool _switchLogged;

        /// <summary>Choix disponibles (débloqués et visibles dans le vestiaire du jeu).</summary>
        public static List<byte> AvailableClothes()
        {
            var list = new List<byte>();
            var cm = Custom();
            var mm = ModelManager();
            foreach (Il2Cpp.CharacterModelManager.ModelSwapType t in Enum.GetValues(typeof(Il2Cpp.CharacterModelManager.ModelSwapType)))
            {
                int v = (int)t;
                if (v <= 0 || v > 255 || t.ToString() == "Num" || t.ToString() == "Naked") continue;
                try
                {
                    var info = cm?.GetClothesCustomisationInfo(t);
                    if (info != null && (info._hideInCustomisationScreens || !info.IsEnabled())) continue;
                    if (mm != null && mm.GetCharacterModelFromModelSwapType(t) == null) continue;
                }
                catch { continue; }
                list.Add((byte)v);
            }
            return list;
        }

        public static List<byte> AvailableHats()
        {
            var list = new List<byte>();
            var cm = Custom();
            foreach (Il2Cpp.CustomisationManager.HatCustomisation h in Enum.GetValues(typeof(Il2Cpp.CustomisationManager.HatCustomisation)))
            {
                int v = (int)h;
                if (v < 0 || v > 255) continue;
                try
                {
                    var info = cm?.GetHatCustomisationInfo(h);
                    if (v != 0 && info != null && (info._hideInCustomisationScreens || !info.IsEnabled())) continue;
                }
                catch { continue; }
                list.Add((byte)v);
            }
            return list;
        }

        public static List<byte> AvailableGlasses()
        {
            var list = new List<byte>();
            var cm = Custom();
            foreach (Il2Cpp.CustomisationManager.GlassesCustomisation g in Enum.GetValues(typeof(Il2Cpp.CustomisationManager.GlassesCustomisation)))
            {
                int v = (int)g;
                if (v < 0 || v > 255) continue;
                try
                {
                    var info = cm?.GetGlassesCustomisationInfo(g);
                    if (v != 0 && info != null && (info._hideInCustomisationScreens || !info.IsEnabled())) continue;
                }
                catch { continue; }
                list.Add((byte)v);
            }
            return list;
        }

        /// <summary>
        /// Copie visuelle du policier local, habillé comme un autre joueur.
        /// Astuce : on habille un instant NOTRE personnage avec la tenue de l'autre, on le copie,
        /// puis on remet la nôtre, dans la même image (rien ne s'affiche entre-temps). La copie
        /// garde ainsi un squelette et une tenue correctement reliés.
        /// </summary>
        public static GameObject CloneLocalAs(GameObject playerRoot, Look look, string name, out Animator sourceAnim)
        {
            sourceAnim = null;
            var mm = ModelManager();
            var cm = Custom();
            Look mine = default;
            bool clothesSwapped = false, accSwapped = false;
            try
            {
                TryReadLocal(out mine);
                if (cm != null && (look.Hat != mine.Hat || look.Glasses != mine.Glasses))
                {
                    cm.SetSelectedHatCustomisation((Il2Cpp.CustomisationManager.HatCustomisation)look.Hat, true);
                    cm.SetSelectedGlassesCustomisation((Il2Cpp.CustomisationManager.GlassesCustomisation)look.Glasses, true);
                    accSwapped = true;
                }
                if (mm != null && look.Clothes != 0 && look.Clothes != mine.Clothes)
                {
                    mm.SetModelSwapActiveRuntime((Il2Cpp.CharacterModelManager.ModelSwapType)look.Clothes);
                    clothesSwapped = true;
                    if ((byte)mm.GetCurrentModelSwapType() != look.Clothes)
                        mm.SwitchToModel((Il2Cpp.CharacterModelManager.ModelSwapType)look.Clothes, true);
                }
            }
            catch (Exception e) { Warn("habillage temporaire", e); }

            try
            {
                // Les tenues peuvent être des modèles séparés : on reprend l'Animator affiché
                sourceAnim = AnimatorSync.FindBodyAnimator(playerRoot);
                return sourceAnim != null ? VisualClone.Create(sourceAnim.gameObject, name, keepAnimator: true) : null;
            }
            catch (Exception e) { Warn("copie du modèle", e); return null; }
            finally
            {
                // On remet notre propre tenue, dans la même image
                try
                {
                    if (clothesSwapped)
                    {
                        mm.SetModelSwapActiveRuntime((Il2Cpp.CharacterModelManager.ModelSwapType)mine.Clothes);
                        if ((byte)mm.GetCurrentModelSwapType() != mine.Clothes)
                            mm.SwitchToModel((Il2Cpp.CharacterModelManager.ModelSwapType)mine.Clothes, true);
                    }
                }
                catch { }
                try
                {
                    if (accSwapped)
                    {
                        cm.SetSelectedHatCustomisation((Il2Cpp.CustomisationManager.HatCustomisation)mine.Hat, true);
                        cm.SetSelectedGlassesCustomisation((Il2Cpp.CustomisationManager.GlassesCustomisation)mine.Glasses, true);
                    }
                }
                catch { }
            }
        }

        private static void Warn(string what, Exception e)
        {
            if (_warned) return;
            _warned = true;
            MelonLogger.Warning($"[MP] Apparence ({what}) : {e.Message}");
        }

        public static string ClothesName(byte v) => Humanize(((Il2Cpp.CharacterModelManager.ModelSwapType)v).ToString());
        public static string HatName(byte v) => v == 0 ? "Aucun" : Humanize(((Il2Cpp.CustomisationManager.HatCustomisation)v).ToString());
        public static string GlassesName(byte v) => v == 0 ? "Aucunes" : Humanize(((Il2Cpp.CustomisationManager.GlassesCustomisation)v).ToString());
#else
        public static bool TryReadLocal(out Look look) { look = default; return false; }
        public static void ApplyLocal(Look look, bool preview) { }
        public static List<byte> AvailableClothes() => new List<byte>();
        public static List<byte> AvailableHats() => new List<byte>();
        public static List<byte> AvailableGlasses() => new List<byte>();
        public static GameObject CloneLocalAs(GameObject root, Look l, string n, out Animator src)
        {
            src = AnimatorSync.FindBodyAnimator(root);
            return src != null ? VisualClone.Create(src.gameObject, n, true) : null;
        }
        public static string ClothesName(byte v) => v.ToString();
        public static string HatName(byte v) => v.ToString();
        public static string GlassesName(byte v) => v.ToString();
#endif

        /// <summary>« PoliceStatePolice » -> « Police State Police », « Glasses_Black » -> « Glasses Black ».</summary>
        public static string Humanize(string raw)
        {
            var sb = new StringBuilder(raw.Length + 8);
            for (int i = 0; i < raw.Length; i++)
            {
                char c = raw[i];
                if (c == '_') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(c) && (char.IsLower(raw[i - 1]) || (i + 1 < raw.Length && char.IsLower(raw[i + 1]) && char.IsUpper(raw[i - 1]))))
                    sb.Append(' ');
                sb.Append(c);
            }
            return sb.ToString().Replace("  ", " ").Trim();
        }
    }
}
