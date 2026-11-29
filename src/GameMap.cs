using System;
using MelonLoader;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Point de destination (waypoint) de la carte du jeu : marqueur sur la carte et la
    /// mini-carte, avec l'itinéraire GPS, comme quand le joueur pose un point lui-même.
    /// Le mod ne retire que le point qu'il a posé (pas celui choisi par le joueur).
    /// </summary>
    public static class GameMap
    {
        private static Vector3? _ours;
        private static bool _warned;
#if IL2CPP
        private static Il2Cpp.MapManager _map;
        private static float _nextFind;

        private static Il2Cpp.MapManager Map()
        {
            if (_map == null && Time.unscaledTime >= _nextFind)
            {
                _nextFind = Time.unscaledTime + 5f;
                try { _map = UnityEngine.Object.FindObjectOfType<Il2Cpp.MapManager>(); } catch { }
            }
            return _map;
        }
#endif

        /// <summary>Pose (ou déplace) notre point. Ne fait rien s'il bouge de moins de minMove mètres.</summary>
        public static void SetWaypoint(Vector3 pos, float minMove = 15f)
        {
            if (_ours.HasValue && (_ours.Value - pos).sqrMagnitude < minMove * minMove) return;
#if IL2CPP
            try
            {
                var map = Map();
                if (map == null) return;
                map.SetCustomWaypoint(pos);
                _ours = pos;
            }
            catch (Exception e) { Warn(e); }
#endif
        }

        /// <summary>Retire notre point, si le joueur ne l'a pas remplacé par le sien entre-temps.</summary>
        public static void ClearOurWaypoint()
        {
            if (!_ours.HasValue) return;
#if IL2CPP
            try
            {
                var map = Map();
                if (map != null && map.IsWaypointActive())
                {
                    Vector3 cur = map.GetWaypointWorldPos();
                    Vector2 a = new Vector2(cur.x, cur.z), b = new Vector2(_ours.Value.x, _ours.Value.z);
                    if ((a - b).sqrMagnitude < 10f * 10f) map.ClearCustomWaypoint();
                }
            }
            catch (Exception e) { Warn(e); }
#endif
            _ours = null;
        }

        private static void Warn(Exception e)
        {
            if (_warned) return;
            _warned = true;
            MelonLogger.Warning("[MP] Point sur la carte impossible : " + e.Message);
        }
    }
}
