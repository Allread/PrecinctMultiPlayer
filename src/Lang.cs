using System;
using System.Globalization;
using MelonLoader;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Langue des textes du mod : français ou anglais.
    ///  - « auto » : suit la langue choisie dans le jeu (I2 Localization), sinon celle de Windows ;
    ///    le français pour une langue française, l'anglais pour toutes les autres ;
    ///  - « fr » / « en » : forcée (option Language, ou fenêtre Options F6).
    /// Usage : L.T("texte français", "English text").
    /// Les messages du log restent en anglais (plus simple pour lire les logs des joueurs).
    /// </summary>
    public static class L
    {
        public const string Auto = "auto", French = "fr", English = "en";
        public static readonly string[] Choices = { Auto, French, English };

        /// <summary>Réglage choisi : auto, fr ou en.</summary>
        public static string Setting { get; private set; } = Auto;

        /// <summary>Vrai si les textes s'affichent en français.</summary>
        public static bool Fr { get; private set; }

        private static float _nextDetect;
        private static string _lastDetected = "";

        public static string T(string fr, string en) => Fr ? fr : en;

        // Messages envoyés par le réseau (ex. résultat d'une action, écrit par l'hôte) :
        // les deux langues voyagent ensemble, chaque joueur affiche la sienne.
        private const char Sep = '\u001f';
        public static string Both(string fr, string en) => fr + Sep + en;
        public static string Pick(string msg)
        {
            if (string.IsNullOrEmpty(msg)) return msg ?? "";
            int i = msg.IndexOf(Sep);
            return i < 0 ? msg : (Fr ? msg.Substring(0, i) : msg.Substring(i + 1));
        }

        /// <summary>Nom affiché d'un choix de la liste.</summary>
        public static string ChoiceName(string choice) => choice switch
        {
            French => "Français",
            English => "English",
            _ => T("Automatique (langue du jeu)", "Automatic (game language)"),
        };

        public static void Set(string setting)
        {
            setting = (setting ?? "").Trim().ToLowerInvariant();
            Setting = setting == French || setting == English ? setting : Auto;
            _nextDetect = 0f;
            Refresh();
        }

        /// <summary>En mode auto, relit la langue du jeu toutes les 5 s (elle peut changer dans ses options).</summary>
        public static void Refresh()
        {
            if (Setting == French) { Fr = true; return; }
            if (Setting == English) { Fr = false; return; }
            if (Time.unscaledTime < _nextDetect) return;
            _nextDetect = Time.unscaledTime + 5f;

            string code = GameLanguageCode() ?? SystemLanguageCode();
            Fr = code.StartsWith("fr", StringComparison.OrdinalIgnoreCase);
            if (code != _lastDetected)
            {
                _lastDetected = code;
                MelonLogger.Msg($"[MP] Language: auto, detected \"{code}\" -> {(Fr ? "French" : "English")}");
            }
        }

        // Langue du jeu : I2 Localization (LocalizationManager.CurrentLanguageCode / CurrentLanguage)
        private static Type _i2;
        private static bool _i2Searched;

        private static string GameLanguageCode()
        {
            try
            {
                if (!_i2Searched)
                {
                    _i2Searched = true;
                    foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
                    {
                        _i2 = asm.GetType("Il2CppI2.Loc.LocalizationManager", false) ?? asm.GetType("I2.Loc.LocalizationManager", false);
                        if (_i2 != null) break;
                    }
                }
                if (_i2 == null) return null;
                var code = _i2.GetProperty("CurrentLanguageCode")?.GetValue(null)?.ToString();
                if (!string.IsNullOrEmpty(code)) return code;
                var name = _i2.GetProperty("CurrentLanguage")?.GetValue(null)?.ToString();
                if (!string.IsNullOrEmpty(name))
                    return name.StartsWith("Fr", StringComparison.OrdinalIgnoreCase) ? "fr" : name;
            }
            catch { }
            return null;
        }

        private static string SystemLanguageCode()
        {
            try
            {
                if (Application.systemLanguage == SystemLanguage.French) return "fr";
                return CultureInfo.CurrentUICulture.TwoLetterISOLanguageName;
            }
            catch { return "en"; }
        }
    }
}
