using System.Collections.Generic;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Représentation des autres joueurs.
    ///  - À pied : copie du modèle du policier local, animée avec les paramètres
    ///    Animator reçus du réseau (repli : capsule bleue).
    ///  - En voiture : copie du vrai modèle de voiture avec la bonne livrée
    ///    (repli : boîte blanche).
    /// Aucune collision pour l'instant.
    /// </summary>
    public class RemotePlayers
    {
        private class Remote
        {
            public byte Id;
            public string Name;
            public GameObject Capsule;          // repli
            public GameObject Model;            // policier animé
            public AnimatorSync ModelAnim;
            public GameObject Car;
            public PlayerState Last;
            public float LastTime;
            public bool HasState;
            public int CarType = -1, CarLivery = -1;
            public string CarPrefab, CarPaint;
            public bool CarParked, WasDriving;   // voiture laissée garée quand le joueur en descend
            public int PaintTries;
            public float NextModelTry;
            public Look ModelLook;              // tenue du modèle affiché
            public Look PendingLook;            // tenue reçue, en attente de stabilité
            public float PendingSince;
            public float Speed;                 // vitesse au sol (m/s), déduite des positions reçues

            public Transform BodyRoot => Model != null ? Model.transform : Capsule.transform;
        }

        private readonly Dictionary<byte, Remote> _remotes = new Dictionary<byte, Remote>();

        // Modèle de référence : le policier local
        private Transform _templateRoot;
        private Animator _templateAnim;
        private Vector3 _modelOffsetPos;      // position de l'Animator par rapport à la racine du joueur
        private Quaternion _modelOffsetRot = Quaternion.identity;

        public int Count => _remotes.Count;

        /// <summary>Joueurs distants actuellement au volant : id, nom, voiture affichée.</summary>
        public IEnumerable<(byte id, string name, Transform car)> Drivers()
        {
            foreach (var r in _remotes.Values)
                if (r.HasState && r.Last.InVehicle && r.Car != null && r.Car.activeInHierarchy)
                    yield return (r.Id, r.Name, r.Car.transform);
        }

        /// <summary>Voiture affichée d'un joueur distant, s'il conduit.</summary>
        public Transform DriverCar(byte id)
        {
            if (_remotes.TryGetValue(id, out var r) && r.HasState && r.Last.InVehicle && r.Car != null) return r.Car.transform;
            return null;
        }

        /// <summary>Dernière position connue d'un joueur distant (à pied ou en voiture).</summary>
        public bool TryGetPosition(byte id, out Vector3 pos)
        {
            pos = default;
            if (!_remotes.TryGetValue(id, out var r) || !r.HasState) return false;
            pos = r.Last.InVehicle ? r.Last.VehPos : r.Last.Pos;
            return true;
        }

        /// <summary>À appeler à chaque image avec le joueur local et son Animator.</summary>
        public void SetTemplate(Transform playerRoot, Animator bodyAnimator)
        {
            _templateRoot = playerRoot;
            _templateAnim = bodyAnimator;
        }

        public void Add(byte id, string name)
        {
            if (_remotes.TryGetValue(id, out var existing))
            {
                // Sa position a pu arriver avant son nom : on met le pseudo à jour
                if (!string.IsNullOrEmpty(name)) existing.Name = name;
                return;
            }
            var r = new Remote { Id = id, Name = name };
            r.Capsule = MakeGhost(PrimitiveType.Capsule, $"MP_Player_{id}", new Vector3(0.6f, 0.9f, 0.6f), new Color(0.2f, 0.4f, 1f));
            r.Car = MakeGhost(PrimitiveType.Cube, $"MP_Car_{id}", new Vector3(1.9f, 1.4f, 4.7f), Color.white);
            r.Capsule.SetActive(false);
            r.Car.SetActive(false);
            _remotes[id] = r;
        }

        public void Remove(byte id)
        {
            if (!_remotes.TryGetValue(id, out var r)) return;
            Object.Destroy(r.Capsule);
            if (r.Model != null) Object.Destroy(r.Model);
            Object.Destroy(r.Car);
            _remotes.Remove(id);
        }

        public void Clear()
        {
            foreach (var id in new List<byte>(_remotes.Keys)) Remove(id);
        }

        public void OnState(PlayerState s)
        {
            if (!_remotes.TryGetValue(s.Id, out var r)) { Add(s.Id, L.T("Joueur ", "Player ") + s.Id); r = _remotes[s.Id]; }
            if (r.HasState && s.Seq <= r.Last.Seq) return; // paquet en retard
            if (s.InVehicle && (s.VehicleType != r.CarType || s.Livery != r.CarLivery || (s.VehPrefab ?? "") != (r.CarPrefab ?? "")))
                RebuildCar(r, s);
            // Changement de tenue : on attend qu'elle soit stable 1 s (aperçu de la garde-robe)
            if (!s.Look.Equals(r.PendingLook)) { r.PendingLook = s.Look; r.PendingSince = Time.time; }
            float gap = Time.time - r.LastTime;
            if (r.LastTime > 0f && gap > 0.01f && gap < 1f)
            {
                Vector3 d = s.Pos - r.Last.Pos; d.y = 0f;
                r.Speed = Mathf.Lerp(r.Speed, d.magnitude / gap, 0.5f);
            }
            r.Last = s;
            r.LastTime = Time.time;
            if (!r.HasState)
            {
                PlaceBody(r, s.Pos, s.Rot);
                if (s.InVehicle) r.Car.transform.SetPositionAndRotation(s.VehPos, s.VehRot);
                r.HasState = true;
            }
        }

        public void Update()
        {
            float dt = Time.deltaTime;
            float k = 1f - Mathf.Exp(-15f * dt); // lissage indépendant du framerate
            foreach (var r in _remotes.Values)
            {
                if (!r.HasState) continue;
                var s = r.Last;
                float age = Mathf.Min(Time.time - r.LastTime, 0.25f);

                if (r.Model != null && !r.PendingLook.Equals(r.ModelLook) && Time.time - r.PendingSince > 1f)
                {
                    // Nouvelle tenue : on refait le modèle
                    Object.Destroy(r.Model);
                    r.Model = null;
                    r.ModelAnim = null;
                    r.NextModelTry = 0f;
                }
                if (r.Model == null) TryCreateModel(r);

                // Passager de la voiture d'un autre joueur : on ne l'affiche pas (il est dans la voiture)
                if (s.Passenger)
                {
                    r.Car.SetActive(r.CarParked);
                    r.Capsule.SetActive(false);
                    if (r.Model != null) r.Model.SetActive(false);
                    PlaceBody(r, s.Pos, s.Rot);
                    continue;
                }

                // En descendant, sa voiture reste garée là où il l'a laissée (avant : elle disparaissait)
                if (s.InVehicle) r.CarParked = false;
                else if (r.WasDriving) r.CarParked = true;
                r.WasDriving = s.InVehicle;
                r.Car.SetActive(s.InVehicle || r.CarParked);
                SetCarSolid(r, r.CarParked && !s.InVehicle);
                if (r.Model != null) { r.Model.SetActive(!s.InVehicle); r.Capsule.SetActive(false); }
                else r.Capsule.SetActive(!s.InVehicle);

                if (s.InVehicle)
                {
                    if (r.CarPaint != s.VehPaint && r.PaintTries < 5)
                    {
                        r.PaintTries++;
                        if (VehicleVisual.ApplyPaint(r.Car, s.VehPaint)) { r.CarPaint = s.VehPaint; r.PaintTries = 0; }
                    }
                    Vector3 target = s.VehPos + s.VehVel * age; // extrapolation courte
                    var t = r.Car.transform;
                    if ((t.position - target).sqrMagnitude > 30f * 30f) t.SetPositionAndRotation(target, s.VehRot);
                    t.position = Vector3.Lerp(t.position, target, k);
                    t.rotation = Quaternion.Slerp(t.rotation, s.VehRot, k);
                    PlaceBody(r, t.position, t.rotation); // le corps suit la voiture (caché)
                }
                else
                {
                    // Position/rotation actuelles de la "racine joueur" reconstituée
                    GetBody(r, out var pos, out var rot);
                    if ((pos - s.Pos).sqrMagnitude > 15f * 15f) { pos = s.Pos; rot = s.Rot; } // téléportation
                    Vector3 next = Vector3.Lerp(pos, s.Pos, k);
                    next.y = GroundedY(r, next);
                    PlaceBody(r, next, Quaternion.Slerp(rot, s.Rot, k));
                    // L'Animator peut n'exposer ses paramètres qu'après sa 1re image : on relit si besoin
                    if (r.ModelAnim != null && r.ModelAnim.ParamCount == 0 && !r.ModelAnim.Failed && s.AnimParamCount > 0)
                        r.ModelAnim = new AnimatorSync(r.ModelAnim.Animator);
                    if (r.ModelAnim != null)
                    {
                        try
                        {
                            r.ModelAnim.Apply(s.Anim, s.AnimParamCount, dt);
                            r.ModelAnim.DriveFromSpeed(s.Anim, s.AnimParamCount, Time.time - r.LastTime > 0.5f ? 0f : r.Speed, dt);
                            r.ModelAnim.ApplyStates(s.AnimStates, Time.time);
                        }
                        catch { r.ModelAnim = null; }
                    }
                }
            }
        }

        // ---------- Modèle du policier ----------

        private void TryCreateModel(Remote r)
        {
            if (_templateAnim == null || _templateRoot == null || Time.time < r.NextModelTry) return;
            r.NextModelTry = Time.time + 5f;

            // Copie du policier local, habillé un instant comme le joueur distant
            var look = r.PendingLook;
            var model = Appearance.CloneLocalAs(_templateRoot.gameObject, look, $"MP_Cop_{r.Id}", out var srcAnim);
            if (model == null) return;
            var animT = srcAnim != null ? srcAnim.transform : _templateAnim.transform;
            _modelOffsetPos = Quaternion.Inverse(_templateRoot.rotation) * (animT.position - _templateRoot.position);
            _modelOffsetRot = Quaternion.Inverse(_templateRoot.rotation) * animT.rotation;
            r.ModelLook = look;
            if (look.Clothes != 0) MelonLoader.MelonLogger.Msg($"[MP] Outfit of {r.Name}: {look}");

            var anim = model.GetComponent<Animator>();
            if (anim == null) { Object.Destroy(model); return; }
            anim.applyRootMotion = false;                        // c'est le réseau qui déplace le modèle
            anim.cullingMode = AnimatorCullingMode.AlwaysAnimate;

            // Reprend la position actuelle de la capsule
            var capT = r.Capsule.transform;
            Vector3 rootPos = capT.position - Vector3.up * 0.9f;
            r.Model = model;
            r.ModelAnim = new AnimatorSync(anim);
            PlaceBody(r, rootPos, capT.rotation);
            r.Model.SetActive(!r.Last.InVehicle);
            r.Capsule.SetActive(false);
        }

        /// <summary>
        /// Évite le joueur « dans le sol » : si le sol est plus haut que la position reçue
        /// (sol pas encore chargé chez l'autre, marche, trottoir), on remonte les pieds dessus.
        /// On ne descend jamais le joueur (il peut être sur un toit, une voiture...).
        /// </summary>
        private static float GroundedY(Remote r, Vector3 p)
        {
            try
            {
                var hits = Physics.RaycastAll(p + Vector3.up * 1.2f, Vector3.down, 1.6f, ~0, QueryTriggerInteraction.Ignore);
                float best = float.NegativeInfinity;
                foreach (var h in hits)
                {
                    var t = h.collider != null ? h.collider.transform : null;
                    if (t == null || h.collider.attachedRigidbody != null) continue; // décor fixe seulement (pas voitures, caisses...)
                    if (r.Capsule != null && t.IsChildOf(r.Capsule.transform)) continue;
                    if (r.Model != null && t.IsChildOf(r.Model.transform)) continue;
                    if (r.Car != null && t.IsChildOf(r.Car.transform)) continue;
                    if (h.point.y > best) best = h.point.y;
                }
                if (best > p.y + 0.12f && best < p.y + 0.7f) return best;
            }
            catch { }
            return p.y;
        }

        /// <summary>Place le corps à partir de la position/rotation de la racine du joueur distant.</summary>
        private void PlaceBody(Remote r, Vector3 rootPos, Quaternion rootRot)
        {
            if (r.Model != null)
                r.Model.transform.SetPositionAndRotation(rootPos + rootRot * _modelOffsetPos, rootRot * _modelOffsetRot);
            r.Capsule.transform.SetPositionAndRotation(rootPos + Vector3.up * 0.9f, rootRot);
        }

        /// <summary>Inverse de PlaceBody : retrouve la racine du joueur à partir du corps affiché.</summary>
        private void GetBody(Remote r, out Vector3 rootPos, out Quaternion rootRot)
        {
            var c = r.Capsule.transform;
            rootPos = c.position - Vector3.up * 0.9f;
            rootRot = c.rotation;
        }

        // ---------- Voiture ----------

        /// <summary>Remplace la boîte par le vrai modèle de voiture (même type et même livrée).</summary>
        private static void RebuildCar(Remote r, PlayerState s)
        {
            r.CarType = s.VehicleType;
            r.CarLivery = s.Livery;
            r.CarPrefab = s.VehPrefab;
            r.CarPaint = null;
            r.PaintTries = 0;
            if (s.VehicleType <= 0 && string.IsNullOrEmpty(s.VehPrefab)) return; // inconnu : on garde la boîte

            var model = VehicleVisual.Create(s.VehicleType, s.Livery, $"MP_Car_{r.Id}", s.VehPrefab);
            if (model == null) return;

            Vector3 pos = r.Car.transform.position;
            Quaternion rot = r.Car.transform.rotation;
            bool active = r.Car.activeSelf;
            Object.Destroy(r.Car);
            r.Car = model;
            r.Car.transform.SetPositionAndRotation(pos, rot);
            r.Car.SetActive(active);
        }

        // ---------- Affichage ----------

        /// <summary>Pseudos au-dessus des joueurs distants.</summary>
        public void DrawLabels()
        {
            var cam = Camera.main;
            if (cam == null) return;
            foreach (var r in _remotes.Values)
            {
                if (!r.HasState || r.Last.Passenger) continue;
                GetBody(r, out var root, out _);
                var anchor = r.Last.InVehicle ? r.Car.transform.position : root;
                Vector3 sp = cam.WorldToScreenPoint(anchor + Vector3.up * 2.2f);
                if (sp.z <= 0f) continue;
                var rect = new Rect(sp.x - 80f, Screen.height - sp.y - 12f, 160f, 24f);
                string siren = r.Last.InVehicle && r.Last.Siren != 0 ? L.T("  [GYRO]", "  [SIREN]") : "";
                GUI.Label(rect, $"{r.Name}  ({Vector3.Distance(cam.transform.position, anchor):0} m){siren}");
            }
        }

        /// <summary>Voiture garée : on peut la percuter (boîte de la vraie carrosserie). En route : pas de collision.</summary>
        private static void SetCarSolid(Remote r, bool solid)
        {
            if (r.Car == null) return;
            var box = r.Car.GetComponent<BoxCollider>();
            if (box != null && box.enabled != solid) box.enabled = solid;
        }

        private static GameObject MakeGhost(PrimitiveType type, string name, Vector3 scale, Color color)
        {
            var go = GameObject.CreatePrimitive(type);
            go.name = name;
            go.transform.localScale = scale;
            var col = go.GetComponent<Collider>();
            if (col != null) Object.Destroy(col); // pas de collision pour l'instant
            var rend = go.GetComponent<Renderer>();
            if (rend != null) rend.material.color = color;
            Object.DontDestroyOnLoad(go);
            return go;
        }
    }
}
