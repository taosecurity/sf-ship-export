using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Runtime.Versioning;

namespace ShipExport.Core.Drawing;

/// <summary>Writes pictures as an MP4 film: with Windows' own encoder there, and with the installed ffmpeg on Linux.</summary>
internal abstract class MovieFile : IDisposable
{
    /// <summary>Pictures a second.</summary>
    public const int Rate = 30;
    /// <summary>Bits a second. A ship on black needs much less than a film.</summary>
    protected const int BitRate = 6_000_000;

    /// <param name="path">ends in .mp4; a file there is replaced</param>
    /// <exception cref="UserError">This PC has nothing that writes a film.</exception>
    public static MovieFile Create(string path, int width, int height) =>
        OperatingSystem.IsWindows() ? new WindowsMovie(path, width, height) : new FfmpegMovie(path, width, height);

    /// <summary>Adds the next picture, from <see cref="Nv12"/>.</summary>
    public abstract void Add(byte[] nv12);
    /// <summary>Completes the file. Without it the file is of no use.</summary>
    public abstract void Finish();
    public abstract void Dispose();

    /// <summary>The colors as video has them: brightness for each pixel, then two color values for each block of four (BT.709, 16 to 235).</summary>
    public static byte[] Nv12(byte[] rgba, int width, int height)
    {
        if (width % 2 != 0 || height % 2 != 0) throw new ArgumentException("a film's width and height are even");
        var to = new byte[width * height * 3 / 2];
        Parallel.For(0, height / 2, pair =>
        {
            for (int x = 0; x < width; x += 2)
            {
                float r = 0, g = 0, b = 0;
                for (int j = 0; j < 2; j++)
                    for (int i = 0; i < 2; i++)
                    {
                        int at = (2 * pair + j) * width + x + i;
                        float red = rgba[4 * at], green = rgba[4 * at + 1], blue = rgba[4 * at + 2];
                        to[at] = (byte)(16.5f + (0.2126f * red + 0.7152f * green + 0.0722f * blue) * 219 / 255);
                        (r, g, b) = (r + red / 4, g + green / 4, b + blue / 4);
                    }
                float light = 0.2126f * r + 0.7152f * g + 0.0722f * b;
                int c = width * height + pair * width + x;
                to[c] = (byte)(128.5f + (b - light) / 1.8556f * 224 / 255);
                to[c + 1] = (byte)(128.5f + (r - light) / 1.5748f * 224 / 255);
            }
        });
        return to;
    }
}

/// <summary>Media Foundation's sink writer, which every Windows but the N editions has.</summary>
/// <remarks>The numbers in Call are the methods' places in mfobjects.h and mfreadwrite.h of the Windows SDK 10.0.26100.</remarks>
[SupportedOSPlatform("windows")]
internal sealed unsafe partial class WindowsMovie : MovieFile
{
    const string NoEncoder = "Windows can't write the movie, because its media parts are missing. On an N edition of Windows, add the Media Feature Pack in Settings, under Optional features, and restart the PC.";
    const uint Version = 0x00020070;
    static readonly Guid
        Major = new("48eba18e-f8c9-4687-bf11-0a74c9f96a8f"), Sub = new("f7e34c9a-42e8-4714-b74b-cb29d72c35e5"),
        Bits = new("20332624-fb0d-4d9e-bd0d-cbf6786c102e"), Interlace = new("e2724bb8-e676-4806-b4b2-a8d6efb44ccd"),
        FrameSize = new("1652c33d-d6b2-4012-b834-72030849a37d"), FrameRate = new("c459a2e8-3d2c-4e44-b132-fee5156c7bb0"),
        PixelShape = new("c6376a1e-8d0a-4027-be45-6d9a0ad39bb6"), Profile = new("ad76a80b-2d5c-4e0b-b375-64e520137036"),
        Matrix = new("3e23d450-2c75-4d25-a00e-b91670d12327"), Primaries = new("dbfbe4d7-0740-4ee0-8192-850ab0e21935"),
        Curve = new("5fb0fce9-be5c-4935-a811-ec838f8eed93"), Range = new("c21b8ee5-b956-4071-8daf-325edf5cab11"),
        Video = new("73646976-0000-0010-8000-00aa00389b71"), H264 = new("34363248-0000-0010-8000-00aa00389b71"), Nv12Format = new("3231564e-0000-0010-8000-00aa00389b71");

    [LibraryImport("mfplat.dll")] private static partial int MFStartup(uint version, uint flags);
    [LibraryImport("mfplat.dll")] private static partial int MFShutdown();
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMediaType(out nint type);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateSample(out nint sample);
    [LibraryImport("mfplat.dll")] private static partial int MFCreateMemoryBuffer(int size, out nint buffer);
    [LibraryImport("mfreadwrite.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MFCreateSinkWriterFromURL(string path, nint stream, nint attributes, out nint writer);

    nint writer;
    bool started;
    readonly uint stream;
    long frame;

    public WindowsMovie(string path, int width, int height)
    {
        try
        {
            Check(MFStartup(Version, 0), "MFStartup");
            started = true;
            Check(MFCreateSinkWriterFromURL(path, 0, 0, out writer), "MFCreateSinkWriterFromURL");
            uint index;
            nint film = Type(H264, width, height), pictures = 0;
            try
            {
                Set(film, Bits, BitRate);
                Set(film, Profile, 100);   // High
                Check(((delegate* unmanaged[Stdcall]<nint, nint, uint*, int>)Method(writer, 3))(writer, film, &index), "AddStream");
                pictures = Type(Nv12Format, width, height);
                Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, nint, int>)Method(writer, 4))(writer, index, pictures, 0), "SetInputMediaType");
            }
            finally { Release(film); Release(pictures); }
            stream = index;
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(writer, 5))(writer), "BeginWriting");
        }
        catch (Exception x)
        {
            Dispose();
            if (x is DllNotFoundException) throw new UserError(NoEncoder);
            throw;
        }
    }

    public override void Add(byte[] nv12)
    {
        // whole pictures at exact times, so that the last one ends on the second
        long from = frame * 10_000_000 / Rate, to = ++frame * 10_000_000 / Rate;
        nint buffer = 0, sample = 0;
        try
        {
            Check(MFCreateMemoryBuffer(nv12.Length, out buffer), "MFCreateMemoryBuffer");
            byte* at;
            Check(((delegate* unmanaged[Stdcall]<nint, byte**, int*, int*, int>)Method(buffer, 3))(buffer, &at, null, null), "Lock");
            nv12.CopyTo(new Span<byte>(at, nv12.Length));
            Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(buffer, 4))(buffer), "Unlock");
            Check(((delegate* unmanaged[Stdcall]<nint, int, int>)Method(buffer, 6))(buffer, nv12.Length), "SetCurrentLength");
            Check(MFCreateSample(out sample), "MFCreateSample");
            Check(((delegate* unmanaged[Stdcall]<nint, nint, int>)Method(sample, 42))(sample, buffer), "AddBuffer");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(sample, 36))(sample, from), "SetSampleTime");
            Check(((delegate* unmanaged[Stdcall]<nint, long, int>)Method(sample, 38))(sample, to - from), "SetSampleDuration");
            Check(((delegate* unmanaged[Stdcall]<nint, uint, nint, int>)Method(writer, 6))(writer, stream, sample), "WriteSample");
        }
        finally { Release(sample); Release(buffer); }
    }

    public override void Finish() => Check(((delegate* unmanaged[Stdcall]<nint, int>)Method(writer, 11))(writer), "Finalize");

    public override void Dispose()
    {
        Release(writer);
        writer = 0;
        if (started) _ = MFShutdown();
        started = false;
    }

    static nint Type(Guid format, int width, int height)
    {
        Check(MFCreateMediaType(out nint type), "MFCreateMediaType");
        Set(type, Major, Video);
        Set(type, Sub, format);
        Set(type, Interlace, 2);   // whole pictures
        Set(type, FrameSize, Pair(width, height));
        Set(type, FrameRate, Pair(Rate, 1));
        Set(type, PixelShape, Pair(1, 1));
        Set(type, Matrix, 1);      // BT.709, as in Nv12, and so are the next two
        Set(type, Primaries, 2);
        Set(type, Curve, 5);
        Set(type, Range, 2);       // 16 to 235
        return type;
    }

    static ulong Pair(int high, int low) => (ulong)high << 32 | (uint)low;
    static void Set(nint type, Guid key, uint value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, uint, int>)Method(type, 21))(type, &key, value), "SetUINT32");
    static void Set(nint type, Guid key, ulong value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, ulong, int>)Method(type, 22))(type, &key, value), "SetUINT64");
    static void Set(nint type, Guid key, Guid value) => Check(((delegate* unmanaged[Stdcall]<nint, Guid*, Guid*, int>)Method(type, 24))(type, &key, &value), "SetGUID");

    static void* Method(nint it, int place) => (*(void***)it)[place];
    static void Release(nint it) { if (it != 0) Marshal.Release(it); }

    static void Check(int result, string step)
    {
        if (result < 0) throw new IOException($"Windows couldn't write the movie: {step} gave 0x{result:X8} ({Marshal.GetExceptionForHR(result)?.Message}).");
    }
}

/// <summary>The ffmpeg that is installed. It gets the pictures through a pipe.</summary>
internal sealed class FfmpegMovie : MovieFile
{
    readonly Process run;
    readonly Task<string> said;
    bool closed;

    public FfmpegMovie(string path, int width, int height)
    {
        // looked for here, because .NET would start one in the current folder first
        var program = Installed() ?? throw new UserError("The movie needs the program ffmpeg, and it isn't installed. Install the package ffmpeg and try again.");
        var start = new ProcessStartInfo(program) { RedirectStandardInput = true, RedirectStandardError = true, UseShellExecute = false };
        foreach (var word in (string[])["-y", "-loglevel", "error", "-f", "rawvideo", "-pix_fmt", "nv12", "-s", string.Create(CultureInfo.InvariantCulture, $"{width}x{height}"),
            "-r", $"{Rate}", "-color_range", "tv", "-colorspace", "bt709", "-color_primaries", "bt709", "-color_trc", "bt709", "-i", "-",
            "-an", "-b:v", $"{BitRate}", "-pix_fmt", "yuv420p", "-movflags", "+faststart", path]) start.ArgumentList.Add(word);
        try { run = Process.Start(start)!; }
        catch (System.ComponentModel.Win32Exception e) { throw new UserError($"{program} couldn't be started: {e.Message}"); }
        said = run.StandardError.ReadToEndAsync();
    }

    /// <summary>The ffmpeg in a folder of the PATH, or null.</summary>
    internal static string? Installed() => (Environment.GetEnvironmentVariable("PATH") ?? "").Split(Path.PathSeparator)
        .Where(Path.IsPathFullyQualified).Select(folder => Path.Combine(folder, "ffmpeg")).FirstOrDefault(File.Exists);

    public override void Add(byte[] nv12)
    {
        try { run.StandardInput.BaseStream.Write(nv12); }
        catch (IOException) { Finish(); throw; }   // ffmpeg stopped, and Finish says why
    }

    public override void Finish()
    {
        try { run.StandardInput.Close(); } catch (IOException) { }   // ffmpeg stopped before it read everything; its exit code tells
        run.WaitForExit();
        if (run.ExitCode != 0) throw new IOException($"ffmpeg couldn't write the movie: {said.Result.Trim()}");
    }

    public override void Dispose()
    {
        if (closed) return;
        closed = true;
        if (!run.HasExited) run.Kill();
        run.Dispose();
    }
}
