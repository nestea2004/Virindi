namespace AcClient.Core.Dat.Textures;

/// <summary>
/// Pixel formats of RenderSurface (0x06) files. Values are the client's PFID_* constants
/// (mostly D3DFORMAT values; DXTn are FourCC codes). Only a handful occur in the retail dats.
/// </summary>
public enum SurfacePixelFormat : uint
{
    Unknown = 0,
    R8G8B8 = 20,
    A8R8G8B8 = 21,
    X8R8G8B8 = 22,
    R5G6B5 = 23,
    X1R5G5B5 = 24,
    A1R5G5B5 = 25,
    A4R4G4B4 = 26,
    R3G3B2 = 27,
    A8 = 28,
    A8R3G3B2 = 29,
    X4R4G4B4 = 30,
    A2B10G10R10 = 31,
    A8B8G8R8 = 32,
    X8B8G8R8 = 33,
    A2R10G10B10 = 35,
    A8P8 = 40,
    P8 = 41,
    L8 = 50,
    A8L8 = 51,
    A4L4 = 52,
    Index16 = 101,
    Index32 = 102,
    CustomR8G8B8A8 = 240,
    CustomA8B8G8R8 = 241,
    CustomB8G8R8 = 242,
    CustomLscapeR8G8B8 = 243,
    CustomLscapeAlpha = 244,
    CustomRawJpeg = 500,
    Dxt1 = 0x31545844, // "DXT1"
    Dxt2 = 0x32545844,
    Dxt3 = 0x33545844,
    Dxt4 = 0x34545844,
    Dxt5 = 0x35545844,
}
