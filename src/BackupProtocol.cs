using LiteNetLib.Utils;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>Type d'appel radio entre joueurs.</summary>
    public enum BackupKind : byte
    {
        Backup = 1,        // Renfort demandé
        Pursuit = 2,       // En poursuite
        ShotsFired = 3,    // Coups de feu
        OfficerDown = 4,   // Officier à terre
    }

    public enum BackupReplyKind : byte
    {
        Refused = 0,
        Accepted = 1,
        Arrived = 2,
    }

    /// <summary>Appel radio d'un joueur (relayé par l'hôte à tous les autres).</summary>
    public struct BackupCall
    {
        public ushort CallId;
        public byte Sender;
        public BackupKind Kind;
        public Vector3 Pos;

        public void Write(NetDataWriter w)
        {
            w.Put((byte)MsgType.BackupCall);
            w.Put(CallId);
            w.Put(Sender);
            w.Put((byte)Kind);
            Net.PutVec(w, Pos);
        }

        public static BackupCall Read(NetDataReader r) => new BackupCall
        {
            CallId = r.GetUShort(),
            Sender = r.GetByte(),
            Kind = (BackupKind)r.GetByte(),
            Pos = Net.GetVec(r),
        };

        public static string KindName(BackupKind k) => k switch
        {
            BackupKind.Pursuit => L.T("EN POURSUITE", "IN PURSUIT"),
            BackupKind.ShotsFired => L.T("COUPS DE FEU", "SHOTS FIRED"),
            BackupKind.OfficerDown => L.T("OFFICIER À TERRE", "OFFICER DOWN"),
            _ => L.T("RENFORT DEMANDÉ", "BACKUP REQUESTED"),
        };
    }

    /// <summary>Réponse d'un joueur à un appel (accepte / refuse / est sur place).</summary>
    public struct BackupReply
    {
        public ushort CallId;
        public byte Responder;
        public BackupReplyKind Reply;

        public void Write(NetDataWriter w)
        {
            w.Put((byte)MsgType.BackupReply);
            w.Put(CallId);
            w.Put(Responder);
            w.Put((byte)Reply);
        }

        public static BackupReply Read(NetDataReader r) => new BackupReply
        {
            CallId = r.GetUShort(),
            Responder = r.GetByte(),
            Reply = (BackupReplyKind)r.GetByte(),
        };
    }

    /// <summary>Fin d'alerte : l'appelant annule son appel.</summary>
    public struct BackupCancel
    {
        public ushort CallId;
        public byte Sender;

        public void Write(NetDataWriter w)
        {
            w.Put((byte)MsgType.BackupCancel);
            w.Put(CallId);
            w.Put(Sender);
        }

        public static BackupCancel Read(NetDataReader r) => new BackupCancel
        {
            CallId = r.GetUShort(),
            Sender = r.GetByte(),
        };
    }
}
