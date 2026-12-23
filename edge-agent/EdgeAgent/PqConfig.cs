using System.Runtime.InteropServices;

namespace EdgeAgent;

/// <summary>How the client treats post-quantum key exchange.</summary>
public enum PqMode
{
    /// <summary>Offers only the X25519MLKEM768 hybrid group (TLS 1.3).</summary>
    Required,
    /// <summary>Offers the hybrid group first and X25519 as a fallback (TLS 1.3).</summary>
    Preferred,
    /// <summary>Offers no hybrid group (TLS 1.2 and 1.3).</summary>
    Off,
}

/// <summary>
/// The key-exchange groups of the TLS client. .NET has no API for them, so each
/// mode has an OpenSSL config file next to the assembly (openssl/pq-&lt;mode&gt;.cnf)
/// and <see cref="Apply"/> points the process at it through OPENSSL_CONF.
/// </summary>
public static class PqConfig
{
    /// <summary>Accepts exactly "required", "preferred" and "off".</summary>
    public static PqMode Parse(string s) => s switch
    {
        "required" => PqMode.Required,
        "preferred" => PqMode.Preferred,
        "off" => PqMode.Off,
        _ => throw new FormatException($"invalid post-quantum mode \"{s}\": want required, preferred or off"),
    };

    /// <summary>The lower-case name of a mode.</summary>
    public static string Name(PqMode mode) => mode switch
    {
        PqMode.Required => "required",
        PqMode.Preferred => "preferred",
        PqMode.Off => "off",
        _ => throw new ArgumentOutOfRangeException(nameof(mode), mode, $"unknown post-quantum mode {(int)mode}"),
    };

    /// <summary>The OpenSSL config file that pins the groups of a mode.</summary>
    public static string ConfPath(PqMode mode) =>
        Path.Combine(AppContext.BaseDirectory, "openssl", $"pq-{Name(mode)}.cnf");

    /// <summary>The value of the Groups line of the mode's config file.</summary>
    public static string Groups(PqMode mode)
    {
        foreach (var line in File.ReadAllLines(ConfPath(mode)))
        {
            var t = line.Trim();
            if (t.StartsWith("Groups", StringComparison.Ordinal) && t.Contains('='))
                return t[(t.IndexOf('=') + 1)..].Trim();
        }
        throw new InvalidOperationException($"{ConfPath(mode)} has no Groups line");
    }

    /// <summary>
    /// Pins the process's key-exchange groups. It must run before the first
    /// crypto call: OpenSSL reads OPENSSL_CONF once. On Linux it sets the native
    /// environment with libc setenv (Environment.SetEnvironmentVariable does not
    /// reach it). Elsewhere, required and off cannot be honoured and refuse to
    /// start; preferred runs with the platform defaults.
    /// </summary>
    public static unsafe void Apply(PqMode mode)
    {
        var name = Name(mode);
        if (!OperatingSystem.IsLinux())
        {
            if (mode == PqMode.Preferred) return;
            throw new PlatformNotSupportedException($"-pq {name} needs OpenSSL");
        }
        var conf = ConfPath(mode);
        if (!File.Exists(conf)) throw new FileNotFoundException($"post-quantum config for -pq {name} is missing", conf);
        var handle = NativeLibrary.GetMainProgramHandle();
        var setenv = (delegate* unmanaged[Cdecl]<byte*, byte*, int, int>)NativeLibrary.GetExport(handle, "setenv");
        var key = Marshal.StringToCoTaskMemUTF8("OPENSSL_CONF");
        var val = Marshal.StringToCoTaskMemUTF8(conf);
        try
        {
            if (setenv((byte*)key, (byte*)val, 1) != 0)
                throw new InvalidOperationException("setenv OPENSSL_CONF failed");
        }
        finally
        {
            Marshal.FreeCoTaskMem(key);
            Marshal.FreeCoTaskMem(val);
        }
    }
}
