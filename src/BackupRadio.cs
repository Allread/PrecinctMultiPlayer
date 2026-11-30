using System;
using System.Collections.Generic;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>
    /// Appels radio entre joueurs (inspiré des demandes de la communauté) :
    ///  - Un joueur lance un appel : Renfort, En poursuite, Coups de feu, Officier à terre.
    ///  - Les autres reçoivent un bandeau façon 911 (non bloquant : on peut continuer
    ///    à conduire / tirer) avec la distance, et peuvent Accepter ou Refuser.
    ///  - Ceux qui acceptent ont un marqueur qui suit l'appelant en direct ; l'appelant
    ///    voit qui arrive, puis « sur place » à moins de 25 m.
    ///  - L'appelant peut mettre fin à l'alerte ; sinon elle expire au bout de 3 min.
    /// </summary>
    public class BackupRadio
    {
        public const float AlertTimeout = 180f;   // durée de vie d'un appel
        public const float BannerTime = 45f;      // temps pour accepter/refuser
        public const float ArrivedRange = 25f;

        private class Call
        {
            public BackupCall Data;
            public float Received;
            public bool Answered, Accepted, Arrived;
        }

        // Appels reçus des autres joueurs (le plus récent en premier)
        private readonly List<Call> _calls = new List<Call>();

        // Mon appel en cours (s'il y en a un) et ceux qui y répondent
        private ushort _myCallId;
        private BackupKind _myKind;
        private float _myCallTime;
        private byte _counter;
        private readonly Dictionary<byte, BackupReplyKind> _responders = new Dictionary<byte, BackupReplyKind>();

        public bool HasActiveCall => _myCallId != 0;
        public BackupKind ActiveKind => _myKind;

        private readonly NetSession _session;
        private readonly Func<byte, string> _nameOf;
        private readonly Func<byte, Vector3?> _livePos;
        private readonly Action<string> _feed;

        public BackupRadio(NetSession session, Func<byte, string> nameOf, Func<byte, Vector3?> livePosition, Action<string> feed)
        {
            _session = session;
            _nameOf = nameOf;
            _livePos = livePosition;
            _feed = feed;
            session.BackupCallReceived += OnCall;
            session.BackupReplyReceived += OnReply;
            session.BackupCancelReceived += OnCancel;
        }

        // ---------- Envoi ----------

        public void SendCall(BackupKind kind, Vector3 myPos)
        {
            if (!_session.IsConnected) { _feed(L.T("Radio : pas de session en cours.", "Radio: no session running.")); return; }
            if (_myCallId != 0) _session.SendBackupCancel(new BackupCancel { CallId = _myCallId }); // remplace l'ancien
            _counter = (byte)(_counter == 255 ? 1 : _counter + 1);
            _myCallId = (ushort)((_session.LocalId << 8) | _counter);
            _myKind = kind;
            _myCallTime = Time.time;
            _responders.Clear();
            _session.SendBackupCall(new BackupCall { CallId = _myCallId, Kind = kind, Pos = myPos });
            _feed(L.T($"Radio : appel « {BackupCall.KindName(kind)} » envoyé.", $"Radio: \"{BackupCall.KindName(kind)}\" call sent."));
        }

        public void CancelMyCall()
        {
            if (_myCallId == 0) return;
            _session.SendBackupCancel(new BackupCancel { CallId = _myCallId });
            _myCallId = 0;
            _responders.Clear();
            _feed(L.T("Radio : fin d'alerte.", "Radio: all clear."));
        }

        /// <summary>Accepter / refuser l'appel affiché dans le bandeau.</summary>
        public void Answer(bool accept)
        {
            var c = PendingCall();
            if (c == null) return;
            c.Answered = true;
            c.Accepted = accept;
            _session.SendBackupReply(new BackupReply { CallId = c.Data.CallId, Reply = accept ? BackupReplyKind.Accepted : BackupReplyKind.Refused });
            _feed(accept ? L.T($"Radio : en route vers {_nameOf(c.Data.Sender)}.", $"Radio: en route to {_nameOf(c.Data.Sender)}.") : L.T("Radio : appel refusé.", "Radio: call refused."));
        }

        public bool HasPendingCall => PendingCall() != null;

        // ---------- Réception ----------

        private void OnCall(BackupCall data)
        {
            _calls.RemoveAll(c => c.Data.CallId == data.CallId || c.Data.Sender == data.Sender); // un appel par joueur
            _calls.Insert(0, new Call { Data = data, Received = Time.time });
        }

        private void OnReply(BackupReply rep)
        {
            if (rep.CallId != _myCallId) return; // réponses aux appels des autres : ignorées
            _responders[rep.Responder] = rep.Reply;
            string who = _nameOf(rep.Responder);
            _feed(rep.Reply switch
            {
                BackupReplyKind.Accepted => L.T($"Radio : {who} arrive en renfort.", $"Radio: {who} is coming as backup."),
                BackupReplyKind.Arrived => L.T($"Radio : {who} est sur place.", $"Radio: {who} is on scene."),
                _ => L.T($"Radio : {who} ne peut pas venir.", $"Radio: {who} can't come."),
            });
        }

        private void OnCancel(BackupCancel c)
        {
            int removed = _calls.RemoveAll(x => x.Data.CallId == c.CallId);
            if (removed > 0) _feed(L.T($"Radio : fin d'alerte de {_nameOf(c.Sender)}.", $"Radio: all clear from {_nameOf(c.Sender)}."));
        }

        // ---------- Mise à jour ----------

        public void Update(Vector3? myPos)
        {
            float now = Time.time;
            _calls.RemoveAll(c => now - c.Received > AlertTimeout);
            if (_myCallId != 0 && now - _myCallTime > AlertTimeout) { _myCallId = 0; _responders.Clear(); }

            if (!myPos.HasValue) { WaypointTarget = null; return; }
            foreach (var c in _calls)
            {
                if (!c.Accepted || c.Arrived) continue;
                if (Vector3.Distance(myPos.Value, Where(c)) <= ArrivedRange)
                {
                    c.Arrived = true;
                    _session.SendBackupReply(new BackupReply { CallId = c.Data.CallId, Reply = BackupReplyKind.Arrived });
                    _feed(L.T($"Radio : sur place avec {_nameOf(c.Data.Sender)}.", $"Radio: on scene with {_nameOf(c.Data.Sender)}."));
                }
            }

            // Point GPS vers l'appel accepté le plus récent (suit l'appelant) : posé par Mod
            Call target = null;
            foreach (var c in _calls) if (c.Accepted && !c.Arrived) { target = c; break; }
            WaypointTarget = target != null ? Where(target) : (Vector3?)null;
        }

        /// <summary>Destination GPS voulue par la radio (appel accepté), sinon null.</summary>
        public Vector3? WaypointTarget { get; private set; }

        public void Clear()
        {
            WaypointTarget = null;
            _calls.Clear();
            _myCallId = 0;
            _responders.Clear();
        }

        /// <summary>Position de l'appelant : en direct si on la connaît, sinon celle de l'appel.</summary>
        private Vector3 Where(Call c) => _livePos(c.Data.Sender) ?? c.Data.Pos;

        private Call PendingCall()
        {
            foreach (var c in _calls)
                if (!c.Answered && Time.time - c.Received <= BannerTime) return c;
            return null;
        }

        // ---------- Affichage ----------

        private static GUIStyle _tagStyle;

        /// <summary>Étiquette sur une ligne, centrée sur (x, y), largeur adaptée au texte, avec fond.</summary>
        private static void Tag(float x, float y, string text)
        {
            if (_tagStyle == null) _tagStyle = new GUIStyle(GUI.skin.label) { wordWrap = false, alignment = TextAnchor.MiddleCenter };
            var size = _tagStyle.CalcSize(new GUIContent(text));
            var r = new Rect(x - size.x / 2f - 8f, y - 13f, size.x + 16f, 26f);
            r.x = Mathf.Clamp(r.x, 4f, Screen.width - r.width - 4f);
            r.y = Mathf.Clamp(r.y, 4f, Screen.height - r.height - 4f);
            GUI.Box(r, "");
            GUI.Label(r, text, _tagStyle);
        }

        public void Draw(KeyBindings keys)
        {
            var cam = Camera.main;
            Vector3 me = cam != null ? cam.transform.position : Vector3.zero;

            // Bandeau d'alerte (appel en attente de réponse)
            var p = PendingCall();
            if (p != null)
            {
                float w = 520f, x = (Screen.width - w) / 2f, y = 90f;
                float d = Vector3.Distance(me, Where(p));
                bool urgent = p.Data.Kind == BackupKind.OfficerDown || p.Data.Kind == BackupKind.ShotsFired;
                bool blink = urgent && Mathf.FloorToInt(Time.time * 3f) % 2 == 0;
                GUI.Box(new Rect(x, y, w, 62f), "");
                if (!blink) GUI.Box(new Rect(x, y, w, 62f), "");
                GUI.Label(new Rect(x + 14, y + 8, w - 28, 22),
                    L.T($"APPEL RADIO : {BackupCall.KindName(p.Data.Kind)}, {_nameOf(p.Data.Sender)}, {d:0} m", $"RADIO CALL: {BackupCall.KindName(p.Data.Kind)}, {_nameOf(p.Data.Sender)}, {d:0} m"));
                int left = Mathf.CeilToInt(BannerTime - (Time.time - p.Received));
                GUI.Label(new Rect(x + 14, y + 32, w - 28, 22),
                    L.T($"[{keys.Accept}] Accepter      [{keys.Refuse}] Refuser      ({left} s)", $"[{keys.Accept}] Accept      [{keys.Refuse}] Refuse      ({left} s)"));
            }

            if (cam == null) return;

            // Marqueurs vers les joueurs qu'on rejoint
            foreach (var c in _calls)
            {
                if (!c.Accepted || c.Arrived) continue;
                Vector3 pos = Where(c);
                Vector3 sp = cam.WorldToScreenPoint(pos + Vector3.up * 3f);
                string text = L.T($"▼ RENFORT : {_nameOf(c.Data.Sender)} ({BackupCall.KindName(c.Data.Kind)}) {Vector3.Distance(me, pos):0} m", $"▼ BACKUP: {_nameOf(c.Data.Sender)} ({BackupCall.KindName(c.Data.Kind)}) {Vector3.Distance(me, pos):0} m");
                if (sp.z > 0f) Tag(sp.x, Screen.height - sp.y, text);
                else Tag(Screen.width / 2f, Screen.height - 48f, text + L.T("  (derrière vous)", "  (behind you)")); // derrière la caméra : rappel en bas
            }

            // Mon appel en cours
            if (_myCallId != 0)
            {
                int coming = 0, there = 0;
                foreach (var r in _responders.Values)
                {
                    if (r == BackupReplyKind.Accepted) coming++;
                    else if (r == BackupReplyKind.Arrived) there++;
                }
                GUI.Box(new Rect(10, Screen.height - 70, 360, 50), "");
                GUI.Label(new Rect(20, Screen.height - 64, 340, 22), L.T($"Mon appel : {BackupCall.KindName(_myKind)}", $"My call: {BackupCall.KindName(_myKind)}"));
                GUI.Label(new Rect(20, Screen.height - 44, 340, 22), L.T($"{coming} en route, {there} sur place, [{keys.Radio}] radio / fin d'alerte", $"{coming} en route, {there} on scene, [{keys.Radio}] radio / all clear"));
            }
        }
    }
}
