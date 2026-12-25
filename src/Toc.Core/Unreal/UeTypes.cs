using System.Runtime.InteropServices;

namespace Toc.Core.Unreal;

[StructLayout(LayoutKind.Sequential)]
public record struct FVector(double X, double Y, double Z)
{
    public static FVector operator +(FVector a, FVector b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);
    public static FVector operator -(FVector a, FVector b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);
    public static FVector operator *(FVector a, double s) => new(a.X * s, a.Y * s, a.Z * s);
    public readonly double Length => Math.Sqrt(X * X + Y * Y + Z * Z);
    public readonly double Dot(FVector o) => X * o.X + Y * o.Y + Z * o.Z;
    public readonly bool IsFinite => double.IsFinite(X) && double.IsFinite(Y) && double.IsFinite(Z);
    public readonly bool IsZero => X == 0 && Y == 0 && Z == 0;
}

[StructLayout(LayoutKind.Sequential)]
public record struct FRotator(double Pitch, double Yaw, double Roll)
{
    public readonly FVector Forward
    {
        get
        {
            double p = Pitch * Math.PI / 180, y = Yaw * Math.PI / 180;
            return new(Math.Cos(p) * Math.Cos(y), Math.Cos(p) * Math.Sin(y), Math.Sin(p));
        }
    }
}

[StructLayout(LayoutKind.Sequential)]
public record struct FQuat(double X, double Y, double Z, double W)
{
    public readonly FVector Rotate(FVector v)
    {
        var q = new FVector(X, Y, Z);
        var t = Cross(q, v) * 2;
        return v + t * W + Cross(q, t);
    }
    static FVector Cross(FVector a, FVector b) =>
        new(a.Y * b.Z - a.Z * b.Y, a.Z * b.X - a.X * b.Z, a.X * b.Y - a.Y * b.X);
}

/// <summary>FTransform : rotation, translation, échelle (96 octets, aligné sur 16).</summary>
[StructLayout(LayoutKind.Explicit, Size = 0x60)]
public struct FTransform
{
    [FieldOffset(0x00)] public FQuat Rotation;
    [FieldOffset(0x20)] public FVector Translation;
    [FieldOffset(0x40)] public FVector Scale;

    public readonly FVector TransformPoint(FVector p) =>
        Rotation.Rotate(new(p.X * Scale.X, p.Y * Scale.Y, p.Z * Scale.Z)) + Translation;
}

[StructLayout(LayoutKind.Sequential)]
public struct TArrayHeader
{
    public nint Data;
    public int Num;
    public int Max;
}

/// <summary>En-tête commun de tout UObject (40 octets).</summary>
[StructLayout(LayoutKind.Sequential)]
public struct UObjectHeader
{
    public nint VTable;
    public int Flags;
    public int Index;
    public nint Class;
    public int NameIndex;
    public int NameNumber;
    public nint Outer;
}
