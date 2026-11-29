using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// F6 : « TOUCHES DU MOD ». Clique sur « Modifier » puis appuie sur une lettre
    /// ou un chiffre. Échap annule la saisie en cours. Les touches sont enregistrées
    /// dans MelonPreferences.cfg.
    /// </summary>
    public class KeysDialog : ModalDialog
    {
        private const float RowH = 30f;

        protected override float Width => 460f;
        protected override float Height => 150f + KeyBindings.Labels.Length * RowH;
        protected override string Title => "TOUCHES DU MOD";

        private string[] _keys = new string[KeyBindings.Labels.Length];
        private int _listening = -1;
        private string _error = "";

        /// <summary>Appelé à l'enregistrement avec toutes les touches (ordre de KeyBindings.Labels).</summary>
        public System.Action<string[]> OnSave;

        public void Open(KeyBindings current)
        {
            _keys = current.ToArray();
            _listening = -1;
            _error = "";
            Show();
        }

        protected override bool HandleKey(Event e)
        {
            if (_listening < 0) return false;
            if (e.keyCode == KeyCode.Escape) { _listening = -1; return true; }

            string key = ToKey(e.keyCode);
            if (key == null)
            {
                if (e.keyCode != KeyCode.None) _error = "Seules les lettres (A-Z) et les chiffres (0-9) sont acceptés.";
                return true;
            }
            _keys[_listening] = key;
            _listening = -1;
            _error = "";
            return true;
        }

        protected override void DrawContent(float x, float y)
        {
            float row = y + 36;
            for (int i = 0; i < _keys.Length; i++)
            {
                GUI.Label(new Rect(x + 24, row, 210, 24), KeyBindings.Labels[i]);
                string shown = _listening == i ? "Appuie sur une touche…" : $"[ {_keys[i]} ]";
                GUI.Label(new Rect(x + 240, row, 120, 24), shown);
                if (_listening < 0 && GUI.Button(new Rect(x + Width - 100, row, 80, 24), "Modifier"))
                {
                    _listening = i;
                    _error = "";
                }
                row += RowH;
            }

            GUI.Label(new Rect(x + 20, row + 6, Width - 40, 22),
                _error.Length > 0 ? "Erreur : " + _error
                : _listening >= 0 ? "Échap pour annuler la saisie."
                : "Évite les touches déjà utilisées par le jeu.");

            if (_listening >= 0) return;
            float by = y + Height - 46;
            if (GUI.Button(new Rect(x + 20, by, 130, 30), "Enregistrer")) OnSubmit();
            if (GUI.Button(new Rect(x + 165, by, 130, 30), "Par défaut")) { _keys = (string[])KeyBindings.Defaults.Clone(); _error = ""; }
            if (GUI.Button(new Rect(x + Width - 150, by, 130, 30), "Annuler")) Close();
        }

        protected override void OnSubmit()
        {
            if (_listening >= 0) return;
            for (int i = 0; i < _keys.Length; i++)
                for (int j = i + 1; j < _keys.Length; j++)
                    if (_keys[i] == _keys[j])
                    {
                        _error = $"« {KeyBindings.Labels[i]} » et « {KeyBindings.Labels[j]} » : même touche ({_keys[i]}).";
                        return;
                    }
            Close();
            OnSave?.Invoke((string[])_keys.Clone());
        }

        /// <summary>Lettre ou chiffre correspondant à la touche, sinon null.</summary>
        private static string ToKey(KeyCode k)
        {
            if (k >= KeyCode.A && k <= KeyCode.Z) return ((char)('A' + (k - KeyCode.A))).ToString();
            if (k >= KeyCode.Alpha0 && k <= KeyCode.Alpha9) return ((char)('0' + (k - KeyCode.Alpha0))).ToString();
            return null;
        }
    }
}
