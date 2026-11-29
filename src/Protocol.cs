using LiteNetLib.Utils;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>Types de messages échangés sur le réseau.</summary>
    public enum MsgType : byte
    {
        Hello = 1,        // client -> hôte : version + pseudo
        Welcome = 2,      // hôte -> client : id attribué
        PlayerJoined = 3, // hôte -> tous : un joueur arrive
        PlayerLeft = 4,   // hôte -> tous : un joueur part
        State = 5,        // tous : position du joueur / de sa voiture (20 Hz)
        Chat = 6,         // tous : message texte
        World = 7,        // hôte -> clients : heure + météo (toutes les 2 s)
        Incidents = 8,    // hôte -> clients : crimes / appels en cours (toutes les secondes)
        Suspects = 9,     // hôte -> clients : suspects des crimes (10 Hz)
        Action = 10,      // client -> hôte : action sur un suspect (menotter, plaquer, tirer...)
        ActionResult = 11,// hôte -> client : résultat de l'action
        BackupCall = 12,  // tous : appel radio (renfort, poursuite, coups de feu, officier à terre)
        BackupReply = 13, // tous : réponse à un appel (accepte / refuse / sur place)
        BackupCancel = 14,// tous : fin d'alerte
        Traffic = 15,     // hôte -> un client : voitures du trafic dans la zone commune (10 Hz)
    }

    /// <summary>État d'un joueur à un instant donné.</summary>
    public struct PlayerState
    {
        public byte Id;
        public uint Seq;
        public Vector3 Pos;
        public Quaternion Rot;
        public bool InVehicle;
        public Vector3 VehPos;
        public Quaternion VehRot;
        public Vector3 VehVel;
        public int VehicleType;  // Il2Cpp.VehicleManager.VehicleType
        public int Livery;       // Il2Cpp.CustomisationManager.VehicleLiveryCustomisation
        public byte Siren;       // Il2Cpp.Siren.SirenState (0 = éteinte)
        public string VehPrefab; // nom du modèle de la voiture
        public string VehPaint;  // identifiant de la peinture
        public bool Passenger;   // passager de la voiture d'un autre joueur (mode passager du mod)
        public byte DriverId;    // id du conducteur si Passenger
        public float[] Anim;     // à pied : paramètres Animator + poids des calques (voir AnimatorSync)
        public byte AnimParamCount;
        public AnimatorSync.LayerState[] AnimStates; // état joué par calque (actions ponctuelles)
        public Look Look;        // tenue, couvre-chef, lunettes (garde-robe)

        public void Write(NetDataWriter w)
        {
            w.Put((byte)MsgType.State);
            w.Put(Id);
            w.Put(Seq);
            Net.PutVec(w, Pos);
            Net.PutQuat(w, Rot);
            bool hasAnim = !InVehicle && !Passenger && Anim != null && Anim.Length > 0;
            byte flags = (byte)((InVehicle ? 1 : 0) | (hasAnim ? 2 : 0) | (Passenger ? 4 : 0));
            w.Put(flags);
            w.Put(Look.Clothes); w.Put(Look.Hat); w.Put(Look.Glasses);
            if (Passenger) w.Put(DriverId);
            if (InVehicle)
            {
                Net.PutVec(w, VehPos);
                Net.PutQuat(w, VehRot);
                Net.PutVec(w, VehVel);
                w.Put((short)VehicleType);
                w.Put((byte)Livery);
                w.Put(Siren);
                w.Put(VehPrefab ?? "", 48);
                w.Put(VehPaint ?? "", 200);
            }
            if (hasAnim)
            {
                int n = System.Math.Min(Anim.Length, AnimatorSync.MaxValues);
                w.Put((byte)n);
                w.Put(AnimParamCount);
                for (int i = 0; i < n; i++) w.Put(Anim[i]);
                int ls = AnimStates == null ? 0 : System.Math.Min(AnimStates.Length, AnimatorSync.MaxLayers);
                w.Put((byte)ls);
                for (int i = 0; i < ls; i++) { w.Put(AnimStates[i].Hash); w.Put(AnimStates[i].Time); }
            }
        }

        public static PlayerState Read(NetDataReader r)
        {
            var s = new PlayerState
            {
                Id = r.GetByte(),
                Seq = r.GetUInt(),
                Pos = Net.GetVec(r),
                Rot = Net.GetQuat(r),
            };
            byte flags = r.GetByte();
            s.InVehicle = (flags & 1) != 0;
            s.Passenger = (flags & 4) != 0;
            s.Look = new Look { Clothes = r.GetByte(), Hat = r.GetByte(), Glasses = r.GetByte() };
            if (s.Passenger) s.DriverId = r.GetByte();
            if (s.InVehicle)
            {
                s.VehPos = Net.GetVec(r);
                s.VehRot = Net.GetQuat(r);
                s.VehVel = Net.GetVec(r);
                s.VehicleType = r.GetShort();
                s.Livery = r.GetByte();
                s.Siren = r.GetByte();
                s.VehPrefab = r.GetString(48);
                s.VehPaint = r.GetString(200);
            }
            if ((flags & 2) != 0)
            {
                int n = r.GetByte();
                if (n > AnimatorSync.MaxValues) throw new System.IO.InvalidDataException("anim trop long");
                s.AnimParamCount = r.GetByte();
                s.Anim = new float[n];
                for (int i = 0; i < n; i++) s.Anim[i] = r.GetFloat();
                int ls = r.GetByte();
                if (ls > AnimatorSync.MaxLayers) throw new System.IO.InvalidDataException("trop de calques");
                s.AnimStates = new AnimatorSync.LayerState[ls];
                for (int i = 0; i < ls; i++) { s.AnimStates[i].Hash = r.GetInt(); s.AnimStates[i].Time = r.GetFloat(); }
            }
            return s;
        }
    }

    public static class Net
    {
        public const int ProtocolVersion = 16;
        public const string ConnectionKey = "PrecinctMP";

        public static void PutVec(NetDataWriter w, Vector3 v) { w.Put(v.x); w.Put(v.y); w.Put(v.z); }
        public static Vector3 GetVec(NetDataReader r) => new Vector3(r.GetFloat(), r.GetFloat(), r.GetFloat());
        public static void PutQuat(NetDataWriter w, Quaternion q) { w.Put(q.x); w.Put(q.y); w.Put(q.z); w.Put(q.w); }
        public static Quaternion GetQuat(NetDataReader r) => new Quaternion(r.GetFloat(), r.GetFloat(), r.GetFloat(), r.GetFloat());
    }
}
