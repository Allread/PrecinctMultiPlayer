using System;
using System.Collections.Generic;
using System.Net.Http;
using System.Threading.Tasks;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// F8 : « DÉBUTER UNE SESSION MULTIJOUEUR ».
    /// Affiche les IP de l'hôte (à donner aux autres joueurs) et le port à ouvrir.
    /// Si une session est déjà hébergée, propose de l'arrêter.
    /// </summary>
    public class HostDialog : ModalDialog
    {
        protected override float Width => 460f;
        protected override float Height => 150f + Mathf.Max(1, _ips.Count) * 26f + 112f + (_running ? 0f : 30f);
        protected override string Title => _running ? L.T("SESSION MULTIJOUEUR EN COURS", "MULTIPLAYER SESSION RUNNING") : L.T("DÉBUTER UNE SESSION MULTIJOUEUR", "START A MULTIPLAYER SESSION");

        private readonly List<(string ip, string label)> _ips = new List<(string, string)>();
        private string _port = "", _error = "", _copied = "", _name = "";
        private bool _running;

        // IP internet : récupérée une fois en arrière-plan, puis gardée en cache
        private static volatile string _publicIp;
        private static volatile string _publicStatus = "";
        private static bool _fetching;

        /// <summary>Appelé au démarrage : (port, pseudo).</summary>
        public System.Action<int, string> OnStart;
        public System.Action OnStop;

        public void Open(int port, bool alreadyHosting, string name)
        {
            _name = name ?? "";
            _port = port.ToString();
            _error = _copied = "";
            _running = alreadyHosting;
            RefreshIps();
            FetchPublicIp();
            Show();
        }

        protected override void DrawContent(float x, float y)
        {
            float row = y + 36;
            GUI.Label(new Rect(x + 20, row, Width - 40, 22), L.T("IP de l'hôte à donner aux autres joueurs :", "Host IP to give to the other players:"));
            row += 26;

            // IP internet (pour jouer sans VPN : nécessite d'ouvrir le port sur la box)
            string pub = _publicIp;
            GUI.Label(new Rect(x + 30, row, 150, 22), pub ?? _publicStatus);
            GUI.Label(new Rect(x + 180, row, 150, 22), L.T("Internet (box)", "Internet (router)"));
            if (pub != null && GUI.Button(new Rect(x + Width - 90, row, 70, 22), _copied == pub ? L.T("Copié", "Copied") : L.T("Copier", "Copy")))
            {
                GUIUtility.systemCopyBuffer = pub;
                _copied = pub;
            }
            row += 30;

            if (_ips.Count == 0)
            {
                GUI.Label(new Rect(x + 30, row, Width - 60, 22), L.T("Aucune adresse réseau trouvée.", "No network address found."));
                row += 26;
            }
            foreach (var (ip, label) in _ips)
            {
                GUI.Label(new Rect(x + 30, row, 150, 22), ip);
                GUI.Label(new Rect(x + 180, row, 150, 22), label);
                if (GUI.Button(new Rect(x + Width - 90, row, 70, 22), _copied == ip ? L.T("Copié", "Copied") : L.T("Copier", "Copy")))
                {
                    GUIUtility.systemCopyBuffer = ip;
                    _copied = ip;
                }
                row += 26;
            }

            row += 6;
            GUI.Label(new Rect(x + 20, row, 80, 22), L.T("Port UDP", "UDP port"));
            if (_running) GUI.Label(new Rect(x + 110, row, 90, 22), _port);
            else _port = GUI.TextField(new Rect(x + 110, row, 90, 22), _port, 5);
            row += 26;
            if (!_running)
            {
                _name = NameField.Draw(x + 20, row + 2, Width - 40, _name);
                row += 30;
            }

            // Texte sur deux lignes (le style par défaut coupe sinon le texte trop long)
            var wrap = new GUIStyle(GUI.skin.label) { wordWrap = true };
            GUI.Label(new Rect(x + 20, row, Width - 40, 40),
                _error.Length > 0 ? L.T("Erreur : ", "Error: ") + _error
                : L.T("IP Internet : ouvre ce port en UDP sur ta box, redirigé vers ce PC. Avec un VPN (Radmin, ZeroTier), rien à ouvrir.", "Internet IP: forward this UDP port on your router to this PC. With a VPN (Radmin, ZeroTier), nothing to open."), wrap);

            string main = _running ? L.T("Arrêter la session", "Stop the session") : L.T("Démarrer", "Start");
            if (GUI.Button(new Rect(x + 20, y + Height - 46, 170, 30), main)) OnSubmit();
            if (GUI.Button(new Rect(x + Width - 190, y + Height - 46, 170, 30), _running ? L.T("Fermer", "Close") : L.T("Annuler", "Cancel"))) Close();
        }

        protected override void OnSubmit()
        {
            if (_running) { Close(); OnStop?.Invoke(); return; }
            if (!PortField.TryParse(_port, out int port)) { _error = L.T("Port invalide (1 à 65535).", "Invalid port (1 to 65535)."); return; }
            string name = PlayerName.Clean(_name);
            if (name.Length == 0) { _error = L.T("Choisis un pseudo (ou clique sur Steam).", "Pick a name (or click Steam)."); return; }
            Close();
            OnStart?.Invoke(port, name);
        }

        private static readonly string[] PublicIpServices =
        {
            "https://api.ipify.org",
            "https://icanhazip.com",
            "https://ifconfig.me/ip",
        };

        /// <summary>Demande l'IP publique à un service web (en tâche de fond, sans bloquer le jeu).</summary>
        private static void FetchPublicIp()
        {
            if (_publicIp != null || _fetching) return;
            _fetching = true;
            _publicStatus = L.T("recherche...", "looking up...");
            Task.Run(async () =>
            {
                using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(5) };
                foreach (var url in PublicIpServices)
                {
                    try
                    {
                        string ip = (await http.GetStringAsync(url)).Trim();
                        if (System.Net.IPAddress.TryParse(ip, out _)) { _publicIp = ip; break; }
                    }
                    catch { /* service suivant */ }
                }
                if (_publicIp == null) _publicStatus = L.T("indisponible", "unavailable");
                _fetching = false;
            });
        }

        /// <summary>Liste les IPv4 de la machine et devine leur type (VPN de jeu, réseau local...).</summary>
        private void RefreshIps()
        {
            _ips.Clear();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up || ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.")) continue; // auto-config sans réseau
                        _ips.Add((ip, Describe(ip, ni.Description)));
                    }
                }
                // VPN de jeu en premier (le plus simple pour jouer entre amis)
                _ips.Sort((a, b) => Rank(a.label).CompareTo(Rank(b.label)));
            }
            catch (System.Exception e) { _error = L.T("lecture des IP impossible : ", "cannot read IPs: ") + e.Message; }
        }

        private static string Describe(string ip, string adapter)
        {
            string a = (adapter ?? "").ToLowerInvariant();
            if (a.Contains("radmin") || ip.StartsWith("26.")) return "Radmin VPN";
            if (a.Contains("zerotier")) return "ZeroTier";
            if (a.Contains("tailscale") || ip.StartsWith("100.")) return "Tailscale";
            if (a.Contains("hamachi") || ip.StartsWith("25.")) return "Hamachi";
            if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || IsPrivate172(ip)) return L.T("Réseau local", "Local network");
            return L.T("Autre", "Other");
        }

        private static int Rank(string label) => label == L.T("Réseau local", "Local network") ? 1 : label == L.T("Autre", "Other") ? 2 : 0;

        private static bool IsPrivate172(string ip)
        {
            var p = ip.Split('.');
            return p.Length == 4 && p[0] == "172" && int.TryParse(p[1], out int b) && b >= 16 && b <= 31;
        }
    }
}
