using FinestSteelCalculator.Core.Common;

namespace FinestSteelCalculator.Infrastructure.Services;

/// <summary>A drawing file that another program holds so that it cannot be read (a sharing violation). Says in words what to do instead of the English
/// .NET text; the original exception stays as <see cref="Exception.InnerException"/> for the log. The text is exact and fixed so that the windows and
/// the tests can recognise it; its English twin is <see cref="MessageEn"/> (registered in UiLanguage).</summary>
public sealed class DrawingFileLockedException : IOException
{
    public const string MessageEt = "Fail on teises programmis lukus – sulge see seal ja proovi uuesti";
    public const string MessageEn = "The file is locked by another program – close it there and try again";

    public string FilePath { get; }

    public DrawingFileLockedException(string path, Exception? inner) : base(MessageEt, inner) => FilePath = path;
}

/// <summary>How the calculator opens a drawing (DXF, BOX) for reading. A CAD program that has the file open usually holds a write handle on it; a plain
/// <c>File.OpenRead</c> / <c>File.ReadAllBytes</c> (share mode "read only") then fails with a raw IOException although nothing is wrong with the file.
/// Reading with every kind of sharing allowed (including a rename or delete by the other program) is what a viewer does. Only when the other program
/// really excludes readers (share mode none) does the open fail, and then with <see cref="DrawingFileLockedException"/>.</summary>
public static class DrawingFileAccess
{
    // ERROR_SHARING_VIOLATION (32) and ERROR_LOCK_VIOLATION (33): the low 16 bits of the HRESULT .NET puts on the IOException.
    private const int SharingViolation = 32, LockViolation = 33;

    /// <summary>True when <paramref name="ex"/> says that another process holds the file (not that it is missing, too long or unreadable for another reason).</summary>
    public static bool IsSharingViolation(IOException ex) => (ex.HResult & 0xFFFF) is SharingViolation or LockViolation;

    /// <summary>Opens <paramref name="path"/> for reading, sharing it with readers, writers and a delete. A sharing violation becomes <see cref="DrawingFileLockedException"/>;
    /// every other failure (missing file, no access) is thrown as it is.</summary>
    public static FileStream OpenRead(string path)
    {
        try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 1 << 16, FileOptions.SequentialScan); }
        catch (IOException ex) when (IsSharingViolation(ex)) { throw new DrawingFileLockedException(path, ex); }
    }

    /// <summary>The whole file as bytes, read through <see cref="OpenRead"/> (what <c>File.ReadAllBytes</c> does, with the sharing of a viewer).</summary>
    public static byte[] ReadAllBytes(string path)
    {
        using var stream = OpenRead(path);
        long length = stream.Length;
        if (length > Array.MaxLength) throw new IOException($"Fail on liiga suur: {length} baiti.").WithEnglish($"The file is too large: {length} bytes.");
        var bytes = new byte[length];
        int read = 0;
        while (read < bytes.Length)
        {
            int n = stream.Read(bytes, read, bytes.Length - read);
            if (n == 0) break;                                   // the other program truncated the file while it was read
            read += n;
        }
        if (read < bytes.Length) Array.Resize(ref bytes, read);
        return bytes;
    }
}
