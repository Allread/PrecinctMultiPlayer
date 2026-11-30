using UnityEngine;

namespace PrecinctMP
{
    /// <summary>F9 : « REJOINDRE UNE SESSION » (IP + port de l'hôte).</summary>
    public class JoinDialog : ModalDialog
    {
        protected override float Width => 360f;
        protected override float Height => 222f;
        protected override string Title => L.T("REJOINDRE UNE SESSION", "JOIN A SESSION");

        private string _ip = "", _port = "", _error = "", _name = "";

        /// <summary>Appelé quand l'utilisateur valide : (ip, port, pseudo).</summary>
        public System.Action<string, int, string> OnJoin;

        public void Open(string ip, int port, string name)
        {
            _name = name ?? "";
            _ip = ip ?? "";
            _port = port.ToString();
            _error = "";
            Show();
        }

        protected override void DrawContent(float x, float y)
        {
            GUI.Label(new Rect(x + 20, y + 40, 80, 22), L.T("Adresse IP", "IP address"));
            GUI.SetNextControlName("mp_ip");
            _ip = GUI.TextField(new Rect(x + 110, y + 40, Width - 130, 22), _ip, 64);

            GUI.Label(new Rect(x + 20, y + 72, 80, 22), "Port");
            _port = GUI.TextField(new Rect(x + 110, y + 72, 90, 22), _port, 5);

            _name = NameField.Draw(x + 20, y + 104, Width - 40, _name);

            if (_error.Length > 0)
                GUI.Label(new Rect(x + 20, y + 134, Width - 40, 22), L.T("Erreur : ", "Error: ") + _error);

            if (GUI.Button(new Rect(x + 20, y + Height - 46, 150, 30), L.T("Rejoindre", "Join"))) OnSubmit();
            if (GUI.Button(new Rect(x + Width - 170, y + Height - 46, 150, 30), L.T("Annuler", "Cancel"))) Close();

            if (FocusPending) { GUI.FocusControl("mp_ip"); FocusPending = false; }
        }

        protected override void OnSubmit()
        {
            string ip = (_ip ?? "").Trim();
            if (ip.Length == 0) { _error = L.T("Indique l'adresse IP de l'hôte.", "Enter the host IP address."); return; }
            if (!PortField.TryParse(_port, out int port)) { _error = L.T("Port invalide (1 à 65535).", "Invalid port (1 to 65535)."); return; }
            string name = PlayerName.Clean(_name);
            if (name.Length == 0) { _error = L.T("Choisis un pseudo (ou clique sur Steam).", "Pick a name (or click Steam)."); return; }
            Close();
            OnJoin?.Invoke(ip, port, name);
        }
    }

    internal static class PortField
    {
        public static bool TryParse(string text, out int port)
            => int.TryParse((text ?? "").Trim(), out port) && port >= 1 && port <= 65535;
    }
}
