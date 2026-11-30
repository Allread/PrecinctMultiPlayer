using System.IO;
using System.Text;
using MelonLoader;
using MelonLoader.Utils;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace PrecinctMP
{
    /// <summary>
    /// F7 : écrit dans UserData/PrecinctMP_dump.txt la hiérarchie autour du
    /// joueur et de la caméra, avec les composants. C'est ce fichier qu'il faut
    /// m'envoyer pour qu'on remplace les heuristiques par les vraies classes du jeu.
    /// </summary>
    public static class Diagnostics
    {
        public static void Dump(LocalPlayer local)
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== PrecinctMP dump ===");
            sb.AppendLine($"Unity {Application.unityVersion}");

            for (int i = 0; i < SceneManager.sceneCount; i++)
            {
                var scene = SceneManager.GetSceneAt(i);
                sb.AppendLine($"Scène {i}: {scene.name} ({scene.rootCount} objets racine)");
            }

            sb.AppendLine();
            sb.AppendLine("--- Objet tagué 'Player' ---");
            GameObject tagged = null;
            try { tagged = GameObject.FindWithTag("Player"); } catch (System.Exception) { }
            if (tagged != null) DumpUp(sb, tagged.transform); else sb.AppendLine("(aucun)");

            sb.AppendLine();
            sb.AppendLine("--- Caméra principale et ses parents ---");
            if (Camera.main != null) DumpUp(sb, Camera.main.transform); else sb.AppendLine("(aucune)");

            if (local.Player != null)
            {
                sb.AppendLine();
                sb.AppendLine("--- Joueur détecté : enfants (2 niveaux) ---");
                DumpDown(sb, local.Player, 0, 2);
            }

            sb.AppendLine();
            sb.AppendLine("--- Rigidbodies lourds à moins de 30 m de la caméra (voitures ?) ---");
            if (Camera.main != null)
            {
                var camPos = Camera.main.transform.position;
                foreach (var rb in Object.FindObjectsOfType<Rigidbody>())
                {
                    if (rb.mass < 300f) continue;
                    float d = Vector3.Distance(rb.position, camPos);
                    if (d > 30f) continue;
                    sb.AppendLine($"{FullPath(rb.transform)}  masse={rb.mass:0}  dist={d:0.0}");
                    sb.AppendLine("    " + Components(rb.gameObject));
                }
            }

#if IL2CPP
            try { DumpBuildings(sb, local.Player != null ? local.Player.position : (Camera.main != null ? Camera.main.transform.position : Vector3.zero)); }
            catch (System.Exception e) { sb.AppendLine("Portes/bâtiments illisibles : " + e.Message); }
#endif

            string file = System.IO.Path.Combine(MelonEnvironment.UserDataDirectory, "PrecinctMP_dump.txt");
            File.WriteAllText(file, sb.ToString());
            MelonLogger.Msg($"[MP] Diagnostic written to {file}");
        }

#if IL2CPP
        /// <summary>
        /// Portes des bâtiments (entrées vers les intérieurs), consommables et vendeurs.
        /// Sert à préparer le mode RP : quels intérieurs existent, lesquels sont fermés hors histoire.
        /// </summary>
        private static void DumpBuildings(StringBuilder sb, Vector3 origin)
        {
            const float Near = 80f;
            sb.AppendLine();
            sb.AppendLine($"--- Portes de bâtiments à moins de {Near:0} m ---");
            var all = Resources.FindObjectsOfTypeAll<Il2Cpp.BuildingEntryPoint>();
            int linkable = 0, total = 0;
            var farLinkable = new StringBuilder();
            foreach (var ep in all)
            {
                if (ep == null || !ep.gameObject.scene.IsValid()) continue;
                total++;
                bool link = false;
                try { link = ep._linkable != Il2Cpp.BuildingEntryPoint.LinkableEntryPoint.NotLinked; } catch { }
                if (link) linkable++;
                float d = Vector3.Distance(ep.transform.position, origin);
                if (d <= Near) sb.AppendLine(DescribeEntry(ep, d));
                else if (link) farLinkable.AppendLine(DescribeEntry(ep, d));
            }
            sb.AppendLine();
            sb.AppendLine($"--- Portes vers un intérieur (liées), plus loin : {linkable} liée(s) sur {total} porte(s) ---");
            sb.Append(farLinkable);

            sb.AppendLine();
            sb.AppendLine("--- Consommables (boissons, nourriture) ---");
            foreach (var c in Resources.FindObjectsOfTypeAll<Il2Cpp.Consumable>())
            {
                if (c == null || !c.gameObject.scene.IsValid()) continue;
                string info = "";
                try { info = $"type={c._consumableType} interaction={c._consumableInteractionType} texte={c.GetInteractionText()}"; } catch (System.Exception e) { info = e.Message; }
                sb.AppendLine($"{FullPath(c.transform)}  {info}  actif={c.gameObject.activeInHierarchy}  dist={Vector3.Distance(c.transform.position, origin):0}");
            }

            sb.AppendLine();
            sb.AppendLine("--- Vendeurs ---");
            foreach (var v in Resources.FindObjectsOfTypeAll<Il2Cpp.FoodVendor>())
            {
                if (v == null || !v.gameObject.scene.IsValid()) continue;
                string type = "";
                try { type = v._vendorType.ToString(); } catch { }
                sb.AppendLine($"{FullPath(v.transform)}  {type}  pos={v.transform.position}  dist={Vector3.Distance(v.transform.position, origin):0}");
            }
        }

        private static string DescribeEntry(Il2Cpp.BuildingEntryPoint ep, float dist)
        {
            var sb = new StringBuilder();
            sb.Append(FullPath(ep.transform)).Append($"  dist={dist:0}  pos={ep.transform.position}");
            try { sb.Append("  id=").Append(ep.UniqueID()); } catch { }
            try { sb.Append("  type=").Append(ep._entryPointType); } catch { }
            try { sb.Append("  liée=").Append(ep._linkable).Append(" -> ").Append(ep.GetLinkedEntryPointUniqueID()); } catch { }
            try { sb.Append("  intérieurDedans=").Append(ep.DoorIsInsideInterior()); } catch { }
            try { sb.Append("  interactionCoupée=").Append(ep._disableInteraction); } catch { }
            try { sb.Append("  forçage=").Append(ep.GetDoorOverrideState()); } catch { }
            try { sb.Append("  bloquéePolice=").Append(ep.IsLockedByPolice()); } catch { }
            try
            {
                var interior = ep.GetBuildingInterior();
                if (interior != null)
                    sb.Append($"  intérieur={interior.gameObject.name} ({interior.GetInteriorType()}, complet={interior.IsFullInterior()})");
            }
            catch { }
            try { var z = ep.GetLocationZone(); if (z != null) sb.Append("  zone=").Append(z.gameObject.name); } catch { }
            try { var l = ep.GetLockable(); if (l != null) sb.Append("  verrou=").Append(l.gameObject.name); } catch { }
            sb.Append("  actif=").Append(ep.gameObject.activeInHierarchy);
            return sb.ToString();
        }
#endif

        private static void DumpUp(StringBuilder sb, Transform t)
        {
            for (int depth = 0; t != null; t = t.parent, depth++)
            {
                sb.AppendLine($"{new string(' ', depth * 2)}{t.name}  [{t.gameObject.tag}]");
                sb.AppendLine($"{new string(' ', depth * 2)}  {Components(t.gameObject)}");
            }
        }

        private static void DumpDown(StringBuilder sb, Transform t, int depth, int max)
        {
            sb.AppendLine($"{new string(' ', depth * 2)}{t.name}: {Components(t.gameObject)}");
            if (depth >= max) return;
            for (int i = 0; i < t.childCount; i++) DumpDown(sb, t.GetChild(i), depth + 1, max);
        }

        private static string Components(GameObject go)
        {
            var parts = new StringBuilder();
            foreach (var c in go.GetComponents<Component>())
            {
                if (c == null) continue;
#if IL2CPP
                parts.Append(c.GetIl2CppType().FullName).Append(", ");
#else
                parts.Append(c.GetType().FullName).Append(", ");
#endif
            }
            return parts.ToString().TrimEnd(',', ' ');
        }

        private static string FullPath(Transform t)
        {
            string p = t.name;
            for (var x = t.parent; x != null; x = x.parent) p = x.name + "/" + p;
            return p;
        }
    }
}
