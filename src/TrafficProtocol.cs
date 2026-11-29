using System.Collections.Generic;
using LiteNetLib.Utils;
using UnityEngine;

namespace PrecinctMP
{
    /// <summary>Une voiture du trafic de l'hôte.</summary>
    public struct TrafficCar
    {
        public ushort Id;
        public short VehicleType;    // Il2Cpp.VehicleManager.VehicleType
        public byte Livery;
        public bool Important;       // arrêtée, interpellée, accidentée, en fuite, en panique...
        public Vector3 Pos;
        public Quaternion Rot;
        public Vector3 Vel;
        public string Prefab;        // nom du modèle chez l'hôte
        public string Paint;         // identifiant de la peinture (RandomMaterialSwap)
    }

    /// <summary>
    /// Trafic partagé (hôte -> un client précis, 10 fois par seconde).
    /// En-tête : zone commune active ?, centre, rayon. Le client coupe son propre
    /// trafic dans la zone tant qu'elle est active.
    /// </summary>
    public static class TrafficProtocol
    {
        public const int MaxCars = 40;
        public const int MaxPacketBytes = 1000;
        // ~60 octets par voiture : 15 à 16 voitures par paquet

        /// <summary>Écrit autant de voitures que possible à partir de start ; renvoie l'index suivant.</summary>
        public static int Write(NetDataWriter w, bool zoneActive, Vector3 center, float radius, List<TrafficCar> cars, int start)
        {
            w.Put((byte)MsgType.Traffic);
            w.Put(zoneActive);
            Net.PutVec(w, center);
            w.Put(radius);
            int countPos = w.Length;
            w.Put((byte)0);

            int end = Mathf.Min(cars.Count, MaxCars), written = 0, i = start;
            for (; i < end; i++)
            {
                int before = w.Length;
                var c = cars[i];
                w.Put(c.Id);
                w.Put(c.VehicleType);
                w.Put(c.Livery);
                w.Put(c.Important);
                Net.PutVec(w, c.Pos);
                Net.PutQuat(w, c.Rot);
                Net.PutVec(w, c.Vel);
                w.Put(c.Prefab ?? "", 48);
                w.Put(c.Paint ?? "", 200);
                if (w.Length > MaxPacketBytes && written > 0) { w.SetPosition(before); break; }
                written++;
            }
            w.Data[countPos] = (byte)written;
            return i;
        }

        public static void Read(NetDataReader r, out bool zoneActive, out Vector3 center, out float radius, List<TrafficCar> into)
        {
            zoneActive = r.GetBool();
            center = Net.GetVec(r);
            radius = r.GetFloat();
            int n = r.GetByte();
            if (n > MaxCars) throw new System.IO.InvalidDataException("trop de voitures");
            for (int i = 0; i < n; i++)
            {
                into.Add(new TrafficCar
                {
                    Id = r.GetUShort(),
                    VehicleType = r.GetShort(),
                    Livery = r.GetByte(),
                    Important = r.GetBool(),
                    Pos = Net.GetVec(r),
                    Rot = Net.GetQuat(r),
                    Vel = Net.GetVec(r),
                    Prefab = r.GetString(48),
                    Paint = r.GetString(200),
                });
            }
        }
    }
}
