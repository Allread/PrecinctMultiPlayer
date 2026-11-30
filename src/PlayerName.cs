using System;
using System.Runtime.InteropServices;
using MelonLoader;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Pseudo du joueur : celui saisi dans F8/F9, sinon le pseudo Steam.
    /// Le pseudo Steam est lu via Steamworks.NET (déjà chargé par le jeu), avec repli
    /// sur l'API C de steam_api64.dll.
    /// </summary>
    public static class PlayerName
    {
        public const int MaxLength = 24;
        public const string Default = "Policier";

        private static string _steam;
        private static bool _steamTried;
        private static float _nextTry;

        /// <summary>Pseudo à utiliser : celui des options s'il est personnalisé, sinon Steam.</summary>
        public static string Effective(string configured)
        {
            string c = Clean(configured);
            if (c.Length > 0 && c != Default) return c;
            return Steam() ?? Default;
        }

        /// <summary>Pseudo Steam, ou null s'il est illisible (Steam pas encore prêt, jeu hors Steam...).</summary>
        public static string Steam()
        {
            if (_steam != null) return _steam;
            if (_steamTried && Time.unscaledTime < _nextTry) return null;
            _steamTried = true;
            _nextTry = Time.unscaledTime + 10f;

            string n = Clean(ViaSteamworksNet() ?? ViaNative());
            if (n.Length == 0) { MelonLogger.Msg("[MP] Steam name not readable yet."); return null; }
            _steam = n;
            MelonLogger.Msg($"[MP] Steam name: {n}");
            return _steam;
        }

        /// <summary>Retire les retours à la ligne et coupe à la longueur maximale.</summary>
        public static string Clean(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            s = s.Replace('\n', ' ').Replace('\r', ' ').Replace('\t', ' ').Trim();
            return s.Length > MaxLength ? s.Substring(0, MaxLength).Trim() : s;
        }

        // Steamworks.NET converti par MelonLoader : Il2CppSteamworks.SteamFriends.GetPersonaName()
        private static string ViaSteamworksNet()
        {
            try
            {
                foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                {
                    var t = asm.GetType("Il2CppSteamworks.SteamFriends", false) ?? asm.GetType("Steamworks.SteamFriends", false);
                    if (t == null) continue;
                    var m = t.GetMethod("GetPersonaName", Type.EmptyTypes);
                    if (m == null) continue;
                    var v = m.Invoke(null, null);
                    if (v != null) return v.ToString();
                }
            }
            catch (Exception e) { MelonLogger.Msg("[MP] Steamworks.NET : " + (e.InnerException ?? e).Message); }
            return null;
        }

        // API C de Steam (déjà chargée et initialisée par le jeu)
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] private static extern IntPtr GetModuleHandle(string name);
        [DllImport("kernel32.dll", CharSet = CharSet.Ansi)] private static extern IntPtr GetProcAddress(IntPtr module, string proc);
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetIface();
        [UnmanagedFunctionPointer(CallingConvention.Cdecl)] private delegate IntPtr GetPersona(IntPtr self);

        private static string ViaNative()
        {
            try
            {
                IntPtr dll = GetModuleHandle("steam_api64.dll");
                if (dll == IntPtr.Zero) return null;
                IntPtr getName = GetProcAddress(dll, "SteamAPI_ISteamFriends_GetPersonaName");
                if (getName == IntPtr.Zero) return null;
                foreach (var ver in new[] { "SteamAPI_SteamFriends_v018", "SteamAPI_SteamFriends_v017", "SteamAPI_SteamFriends_v016", "SteamAPI_SteamFriends_v015" })
                {
                    IntPtr acc = GetProcAddress(dll, ver);
                    if (acc == IntPtr.Zero) continue;
                    IntPtr friends = Marshal.GetDelegateForFunctionPointer<GetIface>(acc)();
                    if (friends == IntPtr.Zero) continue;
                    IntPtr str = Marshal.GetDelegateForFunctionPointer<GetPersona>(getName)(friends);
                    if (str != IntPtr.Zero) return Marshal.PtrToStringUTF8(str);
                }
            }
            catch (Exception e) { MelonLogger.Msg("[MP] steam_api64 : " + e.Message); }
            return null;
        }
    }

    /// <summary>Ligne « Pseudo » commune aux fenêtres F8 et F9.</summary>
    internal static class NameField
    {
        /// <summary>Dessine le champ et le bouton « Steam ». Renvoie le texte saisi.</summary>
        public static string Draw(float x, float y, float width, string value)
        {
            GUI.Label(new Rect(x, y, 80, 22), L.T("Pseudo", "Name"));
            value = GUI.TextField(new Rect(x + 90, y, width - 180, 22), value ?? "", PlayerName.MaxLength);
            string steam = PlayerName.Steam();
            GUI.enabled = steam != null;
            if (GUI.Button(new Rect(x + width - 80, y, 80, 22), "Steam") && steam != null) value = steam;
            GUI.enabled = true;
            return value;
        }
    }
}
