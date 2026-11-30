using System.Collections.Generic;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// F5 : « GARDE-ROBE ». S'ouvre aussi à la connexion (option WardrobeOnConnect).
    /// Tenue, couvre-chef et lunettes parmi ce que le joueur a débloqué au vestiaire du jeu.
    /// Aperçu en direct sur le personnage ; « Valider » garde le choix (comme le vestiaire),
    /// « Annuler » / Échap remet la tenue d'avant.
    /// </summary>
    public class WardrobeDialog : ModalDialog
    {
        protected override float Width => 440f;
        protected override float Height => 250f;
        protected override string Title => L.T("GARDE-ROBE", "WARDROBE");

        // Fenêtre sur la gauche, sans assombrir l'écran : on voit son personnage
        protected override bool DimBackground => false;
        protected override Vector2 Position => new Vector2(40f, (Screen.height - Height) / 2f);

        private List<byte> _clothes = new List<byte>(), _hats = new List<byte>(), _glasses = new List<byte>();
        private int _ci, _hi, _gi;
        private Look _original;
        private bool _changed;
        private string _subtitle = "";

        /// <summary>Appelé après « Valider » avec la tenue choisie.</summary>
        public System.Action<Look> OnSaved;

        public void Open(bool atConnection)
        {
            _subtitle = atConnection ? L.T("Choisis ta tenue pour la patrouille.", "Pick your outfit for the patrol.") : L.T("Les autres joueurs verront ta tenue.", "Other players will see your outfit.");
            _changed = false;
            bool ok = Appearance.TryReadLocal(out _original);
            _clothes = ok ? Appearance.AvailableClothes() : new List<byte>(); // personnage introuvable : garde-robe indisponible
            _hats = Appearance.AvailableHats();
            _glasses = Appearance.AvailableGlasses();
            _ci = IndexOf(_clothes, _original.Clothes);
            _hi = IndexOf(_hats, _original.Hat);
            _gi = IndexOf(_glasses, _original.Glasses);
            MelonLoader.MelonLogger.Msg($"[MP] Wardrobe: {_clothes.Count} outfit(s), {_hats.Count} headwear, {_glasses.Count} glasses; current: {_original}");
            Show();
        }

        /// <summary>Ferme en remettant la tenue d'avant (fin de session, autre fenêtre...).</summary>
        public void Cancel()
        {
            if (!IsOpen) return;
            OnCancel();
            Close();
        }

        protected override void OnCancel()
        {
            if (_changed) Appearance.ApplyLocal(_original, preview: true);
            _changed = false;
        }

        protected override void DrawContent(float x, float y)
        {
            GUI.Label(new Rect(x + 20, y + 28, Width - 40, 22), _subtitle);

            if (_clothes.Count == 0)
            {
                GUI.Label(new Rect(x + 20, y + 70, Width - 40, 60),
                    L.T("Garde-robe indisponible pour l'instant.\nCommence ta patrouille puis réessaie (F5).", "Wardrobe not available yet.\nStart your patrol, then try again (F5)."));
                if (GUI.Button(new Rect(x + Width - 150, y + Height - 46, 130, 30), L.T("Fermer", "Close"))) Close();
                return;
            }

            float row = y + 62;
            if (Row(x, row, L.T("Tenue", "Outfit"), _clothes, ref _ci, Appearance.ClothesName)) Preview();
            row += 40;
            if (_hats.Count > 0 && Row(x, row, L.T("Couvre-chef", "Headwear"), _hats, ref _hi, Appearance.HatName)) Preview();
            row += 40;
            if (_glasses.Count > 0 && Row(x, row, L.T("Lunettes", "Glasses"), _glasses, ref _gi, Appearance.GlassesName)) Preview();

            float by = y + Height - 46;
            if (GUI.Button(new Rect(x + 20, by, 130, 30), L.T("Valider", "Confirm"))) OnSubmit();
            if (GUI.Button(new Rect(x + Width - 150, by, 130, 30), L.T("Annuler", "Cancel"))) { OnCancel(); Close(); }
        }

        /// <summary>Ligne « libellé  &lt;  valeur  &gt; ». Vrai si la valeur a changé.</summary>
        private bool Row(float x, float y, string label, List<byte> values, ref int index, System.Func<byte, string> nameOf)
        {
            GUI.Label(new Rect(x + 20, y + 4, 110, 24), label);
            bool changed = false;
            if (GUI.Button(new Rect(x + 130, y, 34, 28), "<")) { index = (index - 1 + values.Count) % values.Count; changed = true; }
            GUI.Label(new Rect(x + 174, y + 4, Width - 230, 24), nameOf(values[index]));
            if (GUI.Button(new Rect(x + Width - 54, y, 34, 28), ">")) { index = (index + 1) % values.Count; changed = true; }
            return changed;
        }

        private Look Current() => new Look
        {
            Clothes = _clothes.Count > 0 ? _clothes[_ci] : _original.Clothes,
            Hat = _hats.Count > 0 ? _hats[_hi] : _original.Hat,
            Glasses = _glasses.Count > 0 ? _glasses[_gi] : _original.Glasses,
        };

        private void Preview()
        {
            _changed = true;
            Appearance.ApplyLocal(Current(), preview: true);
        }

        protected override void OnSubmit()
        {
            if (_clothes.Count == 0) { Close(); return; }
            var look = Current();
            if (_changed || !look.Equals(_original)) Appearance.ApplyLocal(look, preview: false);
            _changed = false;
            Close();
            OnSaved?.Invoke(look);
        }

        private static int IndexOf(List<byte> list, byte value)
        {
            int i = list.IndexOf(value);
            if (i >= 0) return i;
            if (list.Count == 0) return 0;
            list.Insert(0, value); // tenue actuelle absente de la liste (tenue imposée par le service...) : on la garde
            return 0;
        }
    }
}
