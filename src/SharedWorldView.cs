using System.Collections.Generic;
using System.Text;
using UnityEngine;
#if IL2CPP
using Il2CppFallenTreeGames.CharacterController;
#endif

namespace PrecinctMP
{
    /// <summary>
    /// Client : affiche les crimes et les suspects de l'hôte.
    ///  - Appels : liste dans le HUD + marqueur au-dessus du lieu.
    ///  - Suspects : copie animée d'un personnage du jeu avec la même apparence
    ///    (repli : un passant local quelconque, puis une capsule rouge),
    ///    ou la voiture qu'ils conduisent.
    /// Les suspects non mis à jour depuis 1,5 s sont retirés.
    /// </summary>
    public class SharedWorldView
    {
        // ---------- Appels ----------

        private List<IncidentInfo> _incidents = new List<IncidentInfo>();
        private float _incidentsTime;

        public int IncidentCount => _incidents.Count;

        public void OnIncidents(List<IncidentInfo> list)
        {
            _incidents = list;
            _incidentsTime = Time.time;
        }

        // ---------- Suspects ----------

        private class Suspect
        {
            public ushort Id;
            public SuspectState Last;
            public float LastTime;
            public GameObject Capsule;          // repli + "racine" de référence
            public GameObject Model;
            public AnimatorSync ModelAnim;
            public Vector3 ModelOffsetPos;
            public Quaternion ModelOffsetRot = Quaternion.identity;
            public string ModelName;
            public float NextModelTry;
            public GameObject Car;
            public int CarType = -1;
            public string CarPrefab, CarPaint;
            public int PaintTries;
        }

        private readonly Dictionary<ushort, Suspect> _suspects = new Dictionary<ushort, Suspect>();
        private const float SuspectTimeout = 1.5f;

        public int SuspectCount => _suspects.Count;

        public void OnSuspects(List<SuspectState> list)
        {
            foreach (var s in list)
            {
                if (!_suspects.TryGetValue(s.Id, out var v))
                {
                    v = new Suspect { Id = s.Id };
                    v.Capsule = Ghost(PrimitiveType.Capsule, $"MP_Suspect_{s.Id}", new Vector3(0.6f, 0.9f, 0.6f), new Color(0.9f, 0.2f, 0.2f));
                    v.Capsule.transform.SetPositionAndRotation(s.Pos + Vector3.up * 0.9f, s.Rot);
                    _suspects[s.Id] = v;
                }
                if (s.InVehicle && (s.VehicleType != v.CarType || (s.VehPrefab ?? "") != (v.CarPrefab ?? ""))) RebuildCar(v, s);
                v.Last = s;
                v.LastTime = Time.time;
            }
        }

        public void Update()
        {
            float dt = Time.deltaTime, now = Time.time;
            float k = 1f - Mathf.Exp(-12f * dt);

            List<ushort> gone = null;
            foreach (var v in _suspects.Values)
            {
                if (now - v.LastTime > SuspectTimeout) { (gone ??= new List<ushort>()).Add(v.Id); continue; }
                var s = v.Last;

                if (!s.InVehicle && (v.Model == null || v.ModelName != s.Model)) TryCreateModel(v, s.Model);

                bool showCar = s.InVehicle && v.Car != null;
                if (v.Car != null) v.Car.SetActive(showCar);
                if (v.Model != null) { v.Model.SetActive(!s.InVehicle); v.Capsule.SetActive(false); }
                else v.Capsule.SetActive(!s.InVehicle);

                if (s.InVehicle)
                {
                    if (v.Car == null) continue;
                    if (v.CarPaint != s.VehPaint && v.PaintTries < 5)
                    {
                        v.PaintTries++;
                        if (VehicleVisual.ApplyPaint(v.Car, s.VehPaint)) { v.CarPaint = s.VehPaint; v.PaintTries = 0; }
                    }
                    var t = v.Car.transform;
                    Vector3 target = s.VehPos + s.VehVel * Mathf.Min(now - v.LastTime, 0.25f);
                    if ((t.position - target).sqrMagnitude > 30f * 30f) t.SetPositionAndRotation(target, s.VehRot);
                    t.position = Vector3.Lerp(t.position, target, k);
                    t.rotation = Quaternion.Slerp(t.rotation, s.VehRot, k);
                    Place(v, t.position, t.rotation);
                }
                else
                {
                    var c = v.Capsule.transform;
                    Vector3 root = c.position - Vector3.up * 0.9f;
                    Quaternion rot = c.rotation;
                    if ((root - s.Pos).sqrMagnitude > 15f * 15f) { root = s.Pos; rot = s.Rot; }
                    Place(v, Vector3.Lerp(root, s.Pos, k), Quaternion.Slerp(rot, s.Rot, k));

                    if (v.ModelAnim != null && v.ModelAnim.ParamCount == 0 && !v.ModelAnim.Failed && s.AnimParamCount > 0)
                        v.ModelAnim = new AnimatorSync(v.ModelAnim.Animator);
                    if (v.ModelAnim != null)
                    {
                        try
                        {
                            v.ModelAnim.Apply(s.Anim, s.AnimParamCount, dt);
                            v.ModelAnim.ApplyStates(s.AnimStates, now);
                        }
                        catch { v.ModelAnim = null; }
                    }
                }
            }
            if (gone != null) foreach (var id in gone) Remove(id);
        }

        public void Clear()
        {
            foreach (var id in new List<ushort>(_suspects.Keys)) Remove(id);
            _incidents = new List<IncidentInfo>();
        }

        private void Remove(ushort id)
        {
            if (!_suspects.TryGetValue(id, out var v)) return;
            Object.Destroy(v.Capsule);
            if (v.Model != null) Object.Destroy(v.Model);
            if (v.Car != null) Object.Destroy(v.Car);
            _suspects.Remove(id);
        }

        private static void Place(Suspect v, Vector3 root, Quaternion rot)
        {
            v.Capsule.transform.SetPositionAndRotation(root + Vector3.up * 0.9f, rot);
            if (v.Model != null)
                v.Model.transform.SetPositionAndRotation(root + rot * v.ModelOffsetPos, rot * v.ModelOffsetRot);
        }

        // ---------- Apparence des suspects ----------

        // Modèle de personnage local à copier, par nom d'apparence (cache)
        private readonly Dictionary<string, GameObject> _templates = new Dictionary<string, GameObject>();
        private float _nextTemplateScan;

        private void TryCreateModel(Suspect v, string modelName)
        {
            if (Time.time < v.NextModelTry) return;
            v.NextModelTry = Time.time + 3f;

            var template = FindTemplate(modelName ?? "");
            if (template == null) return;
            var anim = AnimatorSync.FindBodyAnimator(template);
            if (anim == null) return;

            var root = template.transform;
            var at = anim.transform;
            var offPos = Quaternion.Inverse(root.rotation) * (at.position - root.position);
            var offRot = Quaternion.Inverse(root.rotation) * at.rotation;

            var model = VisualClone.Create(anim.gameObject, $"MP_SuspectModel_{v.Id}", keepAnimator: true);
            if (model == null) return;
            var a = model.GetComponent<Animator>();
            if (a == null) { Object.Destroy(model); return; }
            a.applyRootMotion = false;
            a.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            if (v.Model != null) Object.Destroy(v.Model);
            v.Model = model;
            v.ModelAnim = new AnimatorSync(a);
            v.ModelOffsetPos = offPos;
            v.ModelOffsetRot = offRot;
            // Si l'apparence exacte n'existe pas localement, on garde un passant quelconque
            // et on ne retente plus pour ce nom.
            v.ModelName = modelName;
        }

        /// <summary>
        /// Cherche un personnage local (PNJ) avec la même apparence ; sinon n'importe
        /// quel PNJ (apparence approximative). Le joueur local est exclu.
        /// </summary>
        private GameObject FindTemplate(string modelName)
        {
            if (_templates.TryGetValue(modelName, out var cached) && cached != null) return cached;
#if IL2CPP
            if (Time.time < _nextTemplateScan) return _templates.TryGetValue("", out var any) && any != null ? any : null;
            _nextTemplateScan = Time.time + 2f;

            GameObject fallback = null;
            var player = GameApi.PlayerObject();
            try
            {
                foreach (var ch in Object.FindObjectsOfType<Character>())
                {
                    if (ch == null) continue;
                    var go = ch.gameObject;
                    if (player != null && go == player) continue;
                    string name = HostCrimes.ModelName(go);
                    if (name.Length > 0 && !_templates.ContainsKey(name)) _templates[name] = go;
                    if (fallback == null) fallback = go;
                }
            }
            catch { /* scène en cours de chargement */ }

            if (fallback != null) _templates[""] = fallback;
            if (_templates.TryGetValue(modelName, out cached) && cached != null) return cached;
            return fallback;
#else
            return null;
#endif
        }

        private static void RebuildCar(Suspect v, SuspectState s)
        {
            v.CarType = s.VehicleType;
            v.CarPrefab = s.VehPrefab;
            v.CarPaint = null;
            v.PaintTries = 0;
            var car = VehicleVisual.Create(s.VehicleType, 0, $"MP_SuspectCar_{v.Id}", s.VehPrefab);
            if (car == null) car = Ghost(PrimitiveType.Cube, $"MP_SuspectCar_{v.Id}", new Vector3(1.9f, 1.4f, 4.7f), Color.gray);
            car.transform.SetPositionAndRotation(s.VehPos, s.VehRot);
            if (v.Car != null) Object.Destroy(v.Car);
            v.Car = car;
        }

        // ---------- Requêtes pour les actions du client ----------

        /// <summary>Suspect à pied le plus proche de <paramref name="pos"/>.</summary>
        public bool TryGetNearest(Vector3 pos, float maxDist, out ushort id, out float dist, out byte status)
        {
            id = 0; dist = float.MaxValue; status = 0;
            foreach (var v in _suspects.Values)
            {
                if (v.Last.InVehicle) continue;
                float d = Vector3.Distance(pos, v.Capsule.transform.position - Vector3.up * 0.9f);
                if (d < dist) { dist = d; id = v.Id; status = v.Last.Status; }
            }
            return id != 0 && dist <= maxDist;
        }

        /// <summary>
        /// Tir : le segment origin -> target touche-t-il un suspect à pied ?
        /// (test géométrique sur une capsule de 1,8 m, sans collider : les copies
        /// n'ont aucune physique chez le client).
        /// </summary>
        public bool RaycastSuspect(Vector3 origin, Vector3 target, out ushort id, out Vector3 hit)
        {
            id = 0; hit = default;
            Vector3 dir = target - origin;
            float len = dir.magnitude;
            if (len < 0.01f) return false;
            dir /= len;
            float maxAlong = len + 1.5f; // la cible du jeu est parfois juste devant le suspect
            float best = float.MaxValue;

            foreach (var v in _suspects.Values)
            {
                if (v.Last.InVehicle || v.Last.Status == 3 /* mort */) continue;
                Vector3 root = v.Capsule.transform.position - Vector3.up * 0.9f;
                Vector3 a = root + Vector3.up * 0.25f, b = root + Vector3.up * 1.75f;
                if (!RayCapsule(origin, dir, a, b, 0.4f, out float t) || t > maxAlong || t >= best) continue;
                best = t; id = v.Id; hit = origin + dir * t;
            }
            return id != 0;
        }

        /// <summary>Distance du rayon à l'axe de la capsule (approximation suffisante pour un tir).</summary>
        private static bool RayCapsule(Vector3 o, Vector3 d, Vector3 a, Vector3 b, float radius, out float t)
        {
            // Points les plus proches entre le rayon (o + d*s) et le segment [a,b]
            Vector3 u = d, v = b - a, w = o - a;
            float A = Vector3.Dot(u, u), B = Vector3.Dot(u, v), C = Vector3.Dot(v, v);
            float D = Vector3.Dot(u, w), E = Vector3.Dot(v, w);
            float den = A * C - B * B;
            float s = den > 1e-6f ? (B * E - C * D) / den : 0f;
            float q = den > 1e-6f ? (A * E - B * D) / den : (C > 0 ? E / C : 0f);
            q = Mathf.Clamp01(q);
            s = Mathf.Max(0f, Vector3.Dot(a + v * q - o, u) / A);
            t = s;
            return (o + u * s - (a + v * q)).sqrMagnitude <= radius * radius;
        }

        // ---------- HUD ----------

        public void DrawHud(float x, float y)
        {
            var cam = Camera.main;
            if (cam == null || _incidents.Count == 0) return;
            if (Time.time - _incidentsTime > 5f) return; // plus de nouvelles de l'hôte

            // Marqueurs au-dessus des lieux
            foreach (var c in _incidents)
            {
                Vector3 sp = cam.WorldToScreenPoint(c.Pos + Vector3.up * 4f);
                if (sp.z <= 0f) continue;
                float d = Vector3.Distance(cam.transform.position, c.Pos);
                string who = c.HostOnIt ? L.T(" [HÔTE]", " [HOST]") : "";
                GUI.Label(new Rect(sp.x - 110f, Screen.height - sp.y - 12f, 220f, 24f), $"▼ {CrimeName(c.CrimeType)} ({d:0} m){who}");
            }

            // Liste des appels, du plus proche au plus loin
            var sorted = new List<IncidentInfo>(_incidents);
            Vector3 me = cam.transform.position;
            sorted.Sort((a, b) => (a.Pos - me).sqrMagnitude.CompareTo((b.Pos - me).sqrMagnitude));
            int lines = Mathf.Min(sorted.Count, 6);
            GUI.Box(new Rect(x, y, 330, 26 + lines * 18), L.T("APPELS EN COURS (hôte)", "ACTIVE CALLS (host)"));
            for (int i = 0; i < lines; i++)
            {
                var c = sorted[i];
                var sb = new StringBuilder();
                sb.Append(CrimeName(c.CrimeType)).Append(", ").Append(Vector3.Distance(me, c.Pos).ToString("0")).Append(" m");
                if (c.Suspects > 0) sb.Append(", ").Append(c.Resolved).Append('/').Append(c.Suspects).Append(L.T(" suspects", " suspects"));
                if (c.HostOnIt) sb.Append(L.T(" [HÔTE]", " [HOST]"));
                GUI.Label(new Rect(x + 10, y + 22 + i * 18, 320, 20), sb.ToString());
            }
        }

        /// <summary>Pseudos/statuts au-dessus des suspects.</summary>
        public void DrawSuspectLabels()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var v in _suspects.Values)
            {
                Vector3 p = v.Last.InVehicle && v.Car != null ? v.Car.transform.position : v.Capsule.transform.position;
                Vector3 sp = cam.WorldToScreenPoint(p + Vector3.up * 1.6f);
                if (sp.z <= 0f || sp.z > 120f) continue;
                GUI.Label(new Rect(sp.x - 70f, Screen.height - sp.y - 12f, 140f, 24f), "Suspect " + StatusName(v.Last.Status));
            }
        }

        /// <summary>
        /// Suspect que l'hôte poursuit (en voiture, ni arrêté ni menotté), le plus proche de nous :
        /// il reçoit le point GPS chez le client.
        /// </summary>
        public Vector3? PursuitTarget(Vector3 me)
        {
            Vector3? best = null;
            float bestD = float.MaxValue;
            foreach (var v in _suspects.Values)
            {
                var s = v.Last;
                if (!s.InVehicle || v.Car == null || !v.Car.activeInHierarchy) continue;
                if (s.Status >= 2) continue; // arrêté, neutralisé, enfui, menotté
                float d = (v.Car.transform.position - me).sqrMagnitude;
                if (d < bestD) { bestD = d; best = v.Car.transform.position; }
            }
            return best;
        }

        public static string StatusName(byte s) => s switch
        {
            0 => "",
            1 => L.T("(se rend)", "(surrendering)"),
            2 => L.T("(arrêté)", "(arrested)"),
            3 => L.T("(neutralisé)", "(down)"),
            4 => L.T("(enfui)", "(escaped)"),
            5 => L.T("(menotté)", "(restrained)"),
            _ => "",
        };

        /// <summary>« VehicleTheft » -> « Vehicle Theft » (nom de l'enum du jeu).</summary>
        public static string CrimeName(short type)
        {
#if IL2CPP
            string raw = ((Il2Cpp.AmbientCrimeManager.AmbientCrimeType)type).ToString();
#else
            string raw = "Crime " + type;
#endif
            var sb = new StringBuilder(raw.Length + 8);
            for (int i = 0; i < raw.Length; i++)
            {
                char ch = raw[i];
                if (ch == '_') { sb.Append(' '); continue; }
                if (i > 0 && char.IsUpper(ch) && char.IsLower(raw[i - 1])) sb.Append(' ');
                sb.Append(ch);
            }
            return sb.ToString();
        }

        private static GameObject Ghost(PrimitiveType type, string name, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.localScale = scale;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col);
            var rend = go.GetComponent<Renderer>();
            if (rend != null) rend.material.color = color;
            Object.DontDestroyOnLoad(go);
            return go;
        }
    }
}
