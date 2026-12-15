using System;
using System.IO;
using UnityEngine;
using UnityEngine.Rendering;

namespace CupCaperVisuals
{
    public static class CupCaperAssets
    {
        public static void Check()
        {
            foreach (string name in new[] { "Hand", "Nails", "Sleeve", "Glass" })
                if (Resources.Load<TextAsset>("CupCaper/" + name) == null)
                    throw new FileNotFoundException("Copy the complete Assets/Game/Visuals/CupCaperVisuals folder. Missing CupCaper/" + name);
            foreach (string name in new[] { "Skin", "Optics", "Droplet", "Spill", "Water" })
                if (Resources.Load<Shader>("CupCaper/" + name) == null)
                    throw new FileNotFoundException("Missing CupCaper/" + name + ".shader");
        }
        public static Mesh LoadMesh(string name)
        {
            var asset = Resources.Load<TextAsset>("CupCaper/" + name);
            if (asset == null) throw new FileNotFoundException(name);
            using (var reader = new BinaryReader(new MemoryStream(asset.bytes)))
            {
                if (new string(reader.ReadChars(4)) != "CCM1") throw new InvalidDataException(name);
                int nv = reader.ReadInt32(), ni = reader.ReadInt32();
                if (nv < 3 || nv > 1000000 || ni < 3 || ni > 6000000 || asset.bytes.Length != 12L + nv * 24L + ni * 4L)
                    throw new InvalidDataException("Invalid mesh counts: " + name);
                var v = new Vector3[nv]; var n = new Vector3[nv]; var idx = new int[ni];
                for (int i = 0; i < nv; i++) { v[i] = ReadVector(reader); n[i] = ReadVector(reader); }
                for (int i = 0; i < ni; i++) idx[i] = reader.ReadInt32();
                var m = new Mesh { name = "CupCaper_" + name, indexFormat = nv > 65535 ? IndexFormat.UInt32 : IndexFormat.UInt16 };
                m.vertices = v; m.normals = n; m.triangles = idx; m.RecalculateBounds();
                return m;
            }
        }
        static Vector3 ReadVector(BinaryReader b) => new Vector3(b.ReadSingle(), b.ReadSingle(), b.ReadSingle());
        public static Material Material(string shaderName)
        {
            Shader shader = Resources.Load<Shader>("CupCaper/" + shaderName);
            if (shader == null) throw new FileNotFoundException(shaderName);
            return new Material(shader) { name = "CupCaper_" + shaderName };
        }
    }
}
