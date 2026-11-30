using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Fenêtre radio : choisir le type d'appel à envoyer aux autres joueurs.
    /// Pensée pour être rapide en pleine action : touches 1 à 4 pour appeler,
    /// 5 pour la fin d'alerte, Échap pour fermer.
    /// </summary>
    public class RadioDialog : ModalDialog
    {
        protected override float Width => 380f;
        protected override float Height => _activeCall ? 290f : 250f;
        protected override string Title => L.T("RADIO : APPEL AUX JOUEURS", "RADIO: CALL OTHER PLAYERS");

        private static (BackupKind kind, string label)[] Choices => new[]
        {
            (BackupKind.Backup, L.T("1. Renfort demandé", "1. Backup requested")),
            (BackupKind.Pursuit, L.T("2. En poursuite", "2. In pursuit")),
            (BackupKind.ShotsFired, L.T("3. Coups de feu", "3. Shots fired")),
            (BackupKind.OfficerDown, L.T("4. Officier à terre", "4. Officer down")),
        };

        private bool _activeCall;
        public System.Action<BackupKind> OnCall;
        public System.Action OnCancelCall;

        public void Open(bool activeCall)
        {
            _activeCall = activeCall;
            Show();
        }

        protected override bool HandleKey(Event e)
        {
            int n = e.keyCode switch
            {
                KeyCode.Alpha1 or KeyCode.Keypad1 => 1,
                KeyCode.Alpha2 or KeyCode.Keypad2 => 2,
                KeyCode.Alpha3 or KeyCode.Keypad3 => 3,
                KeyCode.Alpha4 or KeyCode.Keypad4 => 4,
                KeyCode.Alpha5 or KeyCode.Keypad5 => 5,
                _ => 0,
            };
            if (n == 0) return false;
            if (n <= 4) Pick(Choices[n - 1].kind);
            else if (_activeCall) { Close(); OnCancelCall?.Invoke(); }
            return true;
        }

        protected override void DrawContent(float x, float y)
        {
            float row = y + 38;
            foreach (var (kind, label) in Choices)
            {
                if (GUI.Button(new Rect(x + 20, row, Width - 40, 32), label)) Pick(kind);
                row += 40;
            }
            if (_activeCall)
            {
                if (GUI.Button(new Rect(x + 20, row, Width - 40, 32), L.T("5. Fin d'alerte (annuler mon appel)", "5. All clear (cancel my call)")))
                {
                    Close();
                    OnCancelCall?.Invoke();
                }
                row += 40;
            }
            if (GUI.Button(new Rect(x + Width - 120, y + Height - 40, 100, 26), L.T("Fermer", "Close"))) Close();
        }

        // Entrée = renfort simple (le plus courant)
        protected override void OnSubmit() => Pick(BackupKind.Backup);

        private void Pick(BackupKind kind)
        {
            Close();
            OnCall?.Invoke(kind);
        }
    }
}
