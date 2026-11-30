using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// F6 : « OPTIONS ». Langue du mod (liste déroulante) et touches du mod.
    /// Pour une touche : « Modifier » puis appuyer sur une lettre ou un chiffre (Échap annule).
    /// Tout est enregistré dans MelonPreferences.cfg.
    /// </summary>
    public class KeysDialog : ModalDialog
    {
        private const float RowH = 30f;
        private const float LangH = 44f;

        protected override float Width => 480f;
        protected override float Height => 150f + LangH + KeyBindings.Count * RowH + (_langOpen ? L.Choices.Length * 26f : 0f);
        protected override string Title => "OPTIONS";

        private string[] _keys = new string[KeyBindings.Count];
        private int _listening = -1;
        private string _error = "";
        private string _lang = L.Auto, _langBefore = L.Auto;
        private bool _langOpen;

        /// <summary>Appelé à l'enregistrement : touches (ordre de KeyBindings.Labels) et langue choisie.</summary>
        public System.Action<string[], string> OnSave;

        public void Open(KeyBindings current)
        {
            _keys = current.ToArray();
            _listening = -1;
            _error = "";
            _lang = _langBefore = L.Setting;
            _langOpen = false;
            Show();
        }

        protected override void OnCancel()
        {
            if (_lang != _langBefore) L.Set(_langBefore); // aperçu de langue annulé
        }

        protected override bool HandleKey(Event e)
        {
            if (_listening < 0) return false;
            if (e.keyCode == KeyCode.Escape) { _listening = -1; return true; }

            string key = ToKey(e.keyCode);
            if (key == null)
            {
                if (e.keyCode != KeyCode.None) _error = L.T("Seules les lettres (A-Z) et les chiffres (0-9) sont acceptés.", "Only letters (A-Z) and digits (0-9) are allowed.");
                return true;
            }
            _keys[_listening] = key;
            _listening = -1;
            _error = "";
            return true;
        }

        protected override void DrawContent(float x, float y)
        {
            // --- Langue : liste déroulante (aperçu immédiat) ---
            float row = y + 36;
            GUI.Label(new Rect(x + 24, row + 3, 150, 24), L.T("Langue du mod", "Mod language"));
            if (GUI.Button(new Rect(x + 180, row, Width - 204, 26), L.ChoiceName(_lang) + (_langOpen ? "  ▲" : "  ▼")))
                _langOpen = !_langOpen;
            row += 30;
            if (_langOpen)
            {
                foreach (var c in L.Choices)
                {
                    if (GUI.Button(new Rect(x + 180, row, Width - 204, 24), (c == _lang ? "> " : "") + L.ChoiceName(c)))
                    {
                        _lang = c;
                        _langOpen = false;
                        L.Set(c); // aperçu : la fenêtre change de langue tout de suite
                    }
                    row += 26;
                }
            }
            row += LangH - 30;

            // --- Touches ---
            GUI.Label(new Rect(x + 24, row - 12, Width - 48, 20), L.T("Touches du mod", "Mod keys"));
            row += 10;
            var labels = KeyBindings.Labels;
            for (int i = 0; i < _keys.Length; i++)
            {
                GUI.Label(new Rect(x + 24, row, 220, 24), labels[i]);
                string shown = _listening == i ? L.T("Appuie sur une touche…", "Press a key…") : $"[ {_keys[i]} ]";
                GUI.Label(new Rect(x + 250, row, 120, 24), shown);
                if (_listening < 0 && GUI.Button(new Rect(x + Width - 100, row, 80, 24), L.T("Modifier", "Change")))
                {
                    _listening = i;
                    _error = "";
                }
                row += RowH;
            }

            GUI.Label(new Rect(x + 20, row + 6, Width - 40, 22),
                _error.Length > 0 ? L.T("Erreur : ", "Error: ") + _error
                : _listening >= 0 ? L.T("Échap pour annuler la saisie.", "Esc to cancel.")
                : L.T("Évite les touches déjà utilisées par le jeu.", "Avoid keys already used by the game."));

            if (_listening >= 0) return;
            float by = y + Height - 46;
            if (GUI.Button(new Rect(x + 20, by, 130, 30), L.T("Enregistrer", "Save"))) OnSubmit();
            if (GUI.Button(new Rect(x + 165, by, 130, 30), L.T("Par défaut", "Defaults"))) { _keys = (string[])KeyBindings.Defaults.Clone(); _error = ""; }
            if (GUI.Button(new Rect(x + Width - 150, by, 130, 30), L.T("Annuler", "Cancel"))) { OnCancel(); Close(); }
        }

        protected override void OnSubmit()
        {
            if (_listening >= 0) return;
            var labels = KeyBindings.Labels;
            for (int i = 0; i < _keys.Length; i++)
                for (int j = i + 1; j < _keys.Length; j++)
                    if (_keys[i] == _keys[j])
                    {
                        _error = L.T($"« {labels[i]} » et « {labels[j]} » : même touche ({_keys[i]}).",
                                     $"\"{labels[i]}\" and \"{labels[j]}\": same key ({_keys[i]}).");
                        return;
                    }
            Close();
            OnSave?.Invoke((string[])_keys.Clone(), _lang);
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
