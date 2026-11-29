using System.Collections.Generic;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Synchronisation des animations du policier à pied.
    ///
    /// Le jeu anime le personnage via un Animator Unity piloté par des paramètres
    /// (vitesse, direction, accroupi, arme...). Les deux joueurs ont le même
    /// AnimatorController, donc les paramètres sont dans le même ordre : on
    /// envoie leurs valeurs (et le poids des calques), et le modèle distant joue
    /// les mêmes animations, sans avoir besoin de connaître leurs noms.
    ///
    /// Actions ponctuelles (menotter, tirer, sauter, frapper...) : elles passent
    /// souvent par des « Triggers », illisibles. On envoie donc aussi l'état
    /// d'animation joué sur chaque calque (hash + avancement) ; si le modèle
    /// distant ne joue pas le même état, on le fait basculer dessus (CrossFade).
    /// </summary>
    public class AnimatorSync
    {
        public const int MaxValues = 96;
        public const int MaxLayers = 8;

        /// <summary>État joué sur un calque.</summary>
        public struct LayerState
        {
            public int Hash;          // fullPathHash de l'état
            public float Time;        // normalizedTime (0..1 = un cycle)
        }

        private float[] _mismatchSince = new float[MaxLayers];
        private static bool _paramWarned;

        private readonly Animator _anim;
        private readonly int[] _hashes;
        private readonly AnimatorControllerParameterType[] _types;

        public Animator Animator => _anim;
        private int _forwardIndex = -1;
        private static bool _valuesLogged;
        public int ParamCount => _hashes.Length;
        /// <summary>Lecture des paramètres impossible : ne pas réessayer.</summary>
        public bool Failed { get; private set; }

        public AnimatorSync(Animator anim)
        {
            _anim = anim;
            var hashes = new List<int>();
            var types = new List<AnimatorControllerParameterType>();
            // Animator.parameters (tableau) plante en IL2CPP avec Unity 6 :
            // on lit les paramètres un par un. Si même ça échoue, on continue
            // sans paramètres : la synchro des états d'animation suffit à animer.
            try
            {
                int count = anim.parameterCount;
                for (int i = 0; i < count && hashes.Count < MaxValues / 2; i++)
                {
                    var p = anim.GetParameter(i);
                    if (p == null || p.type == AnimatorControllerParameterType.Trigger) continue;
                    hashes.Add(p.nameHash);
                    types.Add(p.type);
                }
            }
            catch (System.Exception e)
            {
                hashes.Clear();
                types.Clear();
                Failed = true;
                // Repli : paramètres de déplacement connus du jeu (marche, course, pas de côté)
                foreach (var (hash, name) in KnownLocomotion())
                {
                    hashes.Add(hash);
                    types.Add(AnimatorControllerParameterType.Float);
                    if (name == "FreeForwardInput") _forwardIndex = hashes.Count - 1;
                }
                if (!_paramWarned)
                {
                    _paramWarned = true;
                    MelonLoader.MelonLogger.Msg($"[MP] Liste des paramètres d'animation illisible ({e.Message}) : synchro des états + {hashes.Count} paramètre(s) de déplacement connus.");
                }
            }
            _hashes = hashes.ToArray();
            _types = types.ToArray();
        }

        /// <summary>Valeurs à envoyer : [paramètres..., poids des calques 1..n].</summary>
        public float[] Capture(out byte paramCount)
        {
            int layers = Mathf.Min(Mathf.Max(0, _anim.layerCount - 1), MaxValues - _hashes.Length);
            var v = new float[_hashes.Length + layers];
            for (int i = 0; i < _hashes.Length; i++)
            {
                switch (_types[i])
                {
                    case AnimatorControllerParameterType.Float: v[i] = _anim.GetFloat(_hashes[i]); break;
                    case AnimatorControllerParameterType.Int: v[i] = _anim.GetInteger(_hashes[i]); break;
                    case AnimatorControllerParameterType.Bool: v[i] = _anim.GetBool(_hashes[i]) ? 1f : 0f; break;
                }
            }
            for (int l = 0; l < layers; l++) v[_hashes.Length + l] = _anim.GetLayerWeight(l + 1);
            paramCount = (byte)_hashes.Length;
            // Une fois, en mouvement : valeurs lues (pour vérifier dans le log)
            if (!_valuesLogged && _forwardIndex >= 0 && Mathf.Abs(v[_forwardIndex]) > 0.05f)
            {
                _valuesLogged = true;
                var txt = new System.Text.StringBuilder();
                for (int i = 0; i < _hashes.Length; i++) txt.Append(v[i].ToString("0.00")).Append(' ');
                MelonLoader.MelonLogger.Msg("[MP] Paramètres de déplacement lus : " + txt);
            }
            return v;
        }

        public void Apply(float[] v, int paramCount, float dt)
        {
            if (v == null) return;
            int n = Mathf.Min(paramCount, _hashes.Length);
            float k = 1f - Mathf.Exp(-12f * dt); // lissage des floats (vitesse, direction)
            for (int i = 0; i < n; i++)
            {
                switch (_types[i])
                {
                    case AnimatorControllerParameterType.Float:
                        _anim.SetFloat(_hashes[i], Mathf.Lerp(_anim.GetFloat(_hashes[i]), v[i], k)); break;
                    case AnimatorControllerParameterType.Int:
                        _anim.SetInteger(_hashes[i], Mathf.RoundToInt(v[i])); break;
                    case AnimatorControllerParameterType.Bool:
                        _anim.SetBool(_hashes[i], v[i] > 0.5f); break;
                }
            }
            int layers = Mathf.Min(v.Length - paramCount, _anim.layerCount - 1);
            for (int l = 0; l < layers; l++) _anim.SetLayerWeight(l + 1, v[paramCount + l]);
        }

        /// <summary>
        /// Si l'autre joueur n'envoie aucune valeur de déplacement (lecture impossible chez lui)
        /// mais qu'il bouge : on déduit la marche / la course de sa vitesse.
        /// </summary>
        public void DriveFromSpeed(float[] v, int paramCount, float speed, float dt)
        {
            if (_forwardIndex < 0) return;
            if (v != null)
                for (int i = 0; i < Mathf.Min(paramCount, _hashes.Length); i++)
                    if (Mathf.Abs(v[i]) > 0.01f) return; // valeurs reçues : rien à deviner
            float target = speed < 0.3f ? 0f : Mathf.Clamp01(speed / 5.5f);
            int h = _hashes[_forwardIndex];
            float k = 1f - Mathf.Exp(-8f * dt);
            _anim.SetFloat(h, Mathf.Lerp(_anim.GetFloat(h), target, k));
        }

        /// <summary>Hashes des paramètres de déplacement, lus dans les constantes du jeu.</summary>
        private static List<(int hash, string name)> KnownLocomotion()
        {
            var list = new List<(int, string)>();
#if IL2CPP
            void Add(System.Func<int> get, string name)
            {
                try { int h = get(); if (h != 0) list.Add((h, name)); } catch { }
            }
            Add(() => Il2CppFallenTreeGames.CharacterController.CharacterAnimatorConstants.k_animHash_FreeForwardInput, "FreeForwardInput");
            Add(() => Il2CppFallenTreeGames.CharacterController.CharacterAnimatorConstants.k_animHash_FreeChangeInDirection, "FreeChangeInDirection");
            Add(() => Il2CppFallenTreeGames.CharacterController.CharacterAnimatorConstants.k_animHash_StrafeForwardInput, "StrafeForwardInput");
            Add(() => Il2CppFallenTreeGames.CharacterController.CharacterAnimatorConstants.k_animHash_StrafeSidewaysInput, "StrafeSidewaysInput");
            Add(() => Il2CppFallenTreeGames.CharacterController.CharacterAnimatorConstants.k_animHash_CoverSidewaysInput, "CoverSidewaysInput");
#endif
            return list;
        }

        /// <summary>États joués sur chaque calque (si transition en cours : l'état d'arrivée).</summary>
        public LayerState[] CaptureStates()
        {
            int n = Mathf.Min(_anim.layerCount, MaxLayers);
            var st = new LayerState[n];
            for (int l = 0; l < n; l++)
            {
                var info = _anim.IsInTransition(l) ? _anim.GetNextAnimatorStateInfo(l) : _anim.GetCurrentAnimatorStateInfo(l);
                st[l].Hash = info.fullPathHash;
                st[l].Time = info.normalizedTime;
            }
            return st;
        }

        /// <summary>
        /// Fait jouer au modèle distant les mêmes états que le joueur.
        /// On laisse d'abord l'Animator suivre les paramètres ; on ne force que si
        /// l'écart dure (évite les à-coups quand il y arrive tout seul).
        /// </summary>
        public void ApplyStates(LayerState[] st, float now)
        {
            if (st == null) return;
            int n = Mathf.Min(st.Length, Mathf.Min(_anim.layerCount, MaxLayers));
            for (int l = 0; l < n; l++)
            {
                int target = st[l].Hash;
                if (target == 0) continue;

                var cur = _anim.GetCurrentAnimatorStateInfo(l);
                bool inTrans = _anim.IsInTransition(l);
                bool ok = inTrans ? _anim.GetNextAnimatorStateInfo(l).fullPathHash == target
                                  : cur.fullPathHash == target;
                if (ok) { _mismatchSince[l] = 0f; continue; }

                if (_mismatchSince[l] == 0f) { _mismatchSince[l] = now; continue; }
                if (now - _mismatchSince[l] < 0.12f) continue;

                if (!_anim.HasState(l, target)) { _mismatchSince[l] = 0f; continue; }
                // Avancement dans le cycle courant (les animations en boucle dépassent 1)
                float t = st[l].Time;
                t = t > 1f ? t - Mathf.Floor(t) : Mathf.Clamp01(t);
                _anim.CrossFade(target, 0.1f, l, t);
                _mismatchSince[l] = 0f;
            }
        }

        /// <summary>
        /// Animator du corps du joueur : on prend un Animator humanoïde avec un
        /// controller (ignore ceux des armes, accessoires, etc.).
        /// </summary>
        public static Animator FindBodyAnimator(GameObject player)
        {
            if (player == null) return null;
            Animator best = null;
            int bestParams = -1;
            foreach (var a in player.GetComponentsInChildren<Animator>(true))
            {
                if (a == null || a.runtimeAnimatorController == null) continue;
                // Tenues = modèles séparés : on préfère celui qui est affiché
                int score = (a.gameObject.activeInHierarchy ? 2000 : 0) + (a.isHuman ? 1000 : 0);
                try { score += a.parameterCount; } catch { }
                if (score > bestParams) { best = a; bestParams = score; }
            }
            return best;
        }
    }
}
