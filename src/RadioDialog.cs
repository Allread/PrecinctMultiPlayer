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
        protected override string Title => "RADIO — APPEL AUX JOUEURS";

        private static readonly (BackupKind kind, string label)[] Choices =
        {
            (BackupKind.Backup, "1 — Renfort demandé"),
            (BackupKind.Pursuit, "2 — En poursuite"),
            (BackupKind.ShotsFired, "3 — Coups de feu"),
            (BackupKind.OfficerDown, "4 — Officier à terre"),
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
                if (GUI.Button(new Rect(x + 20, row, Width - 40, 32), "5 — Fin d'alerte (annuler mon appel)"))
                {
                    Close();
                    OnCancelCall?.Invoke();
                }
                row += 40;
            }
            if (GUI.Button(new Rect(x + Width - 120, y + Height - 40, 100, 26), "Fermer")) Close();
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
