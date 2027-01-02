using System.Text;

namespace ShipExport.Tests;

/// <summary>Writes a .nif with one box, from nothing but the layout that ModelFiles reads.</summary>
static class MadeUpModel
{
    /// <param name="material">the surface's material; "glass" in it makes the box see-through</param>
    /// <param name="times">how many times the box's 12 triangles are in the model, one over the other</param>
    /// <param name="turned">whether the model's root is turned by a quarter around z</param>
    public static byte[] Box(float x, float y, float z, string material = "", int times = 1, bool turned = false)
    {
        const float scale = 100;
        short At(float v) => (short)MathF.Round(v / scale * 32767);
        var mesh = new Writer().U32(2).U32((uint)(36 * times));
        int[] faces = [0, 1, 3, 0, 3, 2, 4, 6, 7, 4, 7, 5, 0, 4, 5, 0, 5, 1, 2, 3, 7, 2, 7, 6, 0, 2, 6, 0, 6, 4, 1, 5, 7, 1, 7, 3];
        for (int i = 0; i < times; i++) foreach (int f in faces) mesh.U16((ushort)f);
        mesh.F32(scale).U32(0).U32(8);
        for (int i = 0; i < 8; i++)
            mesh.U16((ushort)At((i & 4) != 0 ? x / 2 : -x / 2)).U16((ushort)At((i & 2) != 0 ? y / 2 : -y / 2)).U16((ushort)At((i & 1) != 0 ? z / 2 : -z / 2));
        for (int i = 0; i < 7; i++) mesh.U32(0);

        var node = Place(0, turned).U32(1).U32(1).ToArray();
        var box = Place(512).Bytes(new byte[40]).U32(uint.MaxValue).U32(2).U32(uint.MaxValue).U8(1).U32(12).U32(8).U32(0).Bytes(mesh.ToArray()).Bytes(new byte[3]).ToArray();
        var shader = new Writer().U32(0).ToArray();
        (string Kind, byte[] Body)[] blocks = [("NiNode", node), ("BSGeometry", box), ("BSLightingShaderProperty", shader)];
        var w = new Writer().Ascii("Gamebryo File Format, Version 20.2.0.7\n").U32(0x14020007).U8(1).U32(12).U32((uint)blocks.Length).U32(175).U8(0).U32(0).U8(0).U8(0).U16((ushort)blocks.Length);
        foreach (var b in blocks) w.Str32(b.Kind);
        for (int i = 0; i < blocks.Length; i++) w.U16((ushort)i);
        foreach (var b in blocks) w.U32((uint)b.Body.Length);
        w.U32(1).U32(64).Str32(material).U32(0);
        foreach (var b in blocks) w.Bytes(b.Body);
        return w.U32(1).U32(0).ToArray();
    }

    /// <summary>The start of a node or a shape: no name, at 0, with scale 1.</summary>
    static Writer Place(uint flags, bool turned = false)
    {
        var w = new Writer().U32(uint.MaxValue).U32(0).U32(uint.MaxValue).U32(flags).F32(0).F32(0).F32(0);
        foreach (int v in turned ? [0, -1, 0, 1, 0, 0, 0, 0, 1] : new[] { 1, 0, 0, 0, 1, 0, 0, 0, 1 }) w.F32(v);
        return w.F32(1).U32(uint.MaxValue);
    }

    public static void WriteBox(string path, float x, float y, float z, int times = 1, bool turned = false)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Box(x, y, z, times: times, turned: turned));
    }
}
