using System.Reflection;
using System.Runtime.InteropServices;
using TesseractOCR.InteropDotNet;
using Uxc.Core.Errors;

namespace Uxc.Text.Ocr;

/// <summary>
/// Prepares the process for the native Tesseract libraries: single-threaded OpenMP, and on Linux the distribution's
/// libraries under the names the <c>TesseractOCR</c> package loads (docs/dependencies.md, "OCR engine").
/// </summary>
/// <remarks>
/// <para>
/// <b>Threads.</b> Tesseract parallelises with OpenMP, which reads <c>OMP_THREAD_LIMIT</c> from the native environment
/// once, when the OpenMP runtime loads. So the variable is set in the native environment (libc <c>setenv</c> on Unix;
/// .NET's own setter only changes a managed copy there) before the first engine loads the libraries. A value other
/// than 1 set by the user is refused, and on Linux the loaded runtime's thread limit (<c>omp_get_thread_limit</c>) is
/// asserted to be 1. The Windows natives in the package are built without OpenMP (they import no <c>vcomp</c>
/// runtime), so they are single-threaded by construction.
/// </para>
/// <para>
/// <b>Linux.</b> The package ships Windows natives only. Its loader looks for <c>x64/libtesseract55.dll.so</c> and
/// <c>x64/libleptonica-1.85.0.dll.so</c>; a private directory of symbolic links to the installed
/// <c>libtesseract.so.5</c> and <c>libleptonica.so.6</c> (the pinned <c>linuxPackages</c>) is given to it as its
/// custom search path. Its loader imports <c>libdl</c>, which glibc ships only as <c>libdl.so.2</c>.
/// </para>
/// </remarks>
internal static class OcrNatives
{
    public const string ThreadLimitVariable = "OMP_THREAD_LIMIT";

    private static readonly Lock Gate = new();
    private static bool _prepared;

    private static readonly string[] LinuxLibraryDirectories =
        ["/usr/lib/x86_64-linux-gnu", "/usr/lib64", "/usr/local/lib", "/usr/lib"];

    // Loader file name → installed library names, newest soname first.
    private static readonly (string Link, string[] Installed)[] LinuxLibraries =
    [
        ("libtesseract55.dll.so", ["libtesseract.so.5"]),
        ("libleptonica-1.85.0.dll.so", ["libleptonica.so.6", "liblept.so.5"]),
    ];

    /// <summary>Makes OpenMP single-threaded and the natives loadable; idempotent. Refuses (exit 5) when it cannot.</summary>
    public static void Prepare()
    {
        lock (Gate)
        {
            if (_prepared)
            {
                return;
            }

            RequireSingleThread();
            if (OperatingSystem.IsLinux())
            {
                NativeLibrary.SetDllImportResolver(typeof(LibraryLoader).Assembly, ResolveLibDl);
                LibraryLoader.Instance.CustomSearchPath = LinuxSearchPath();
            }

            _prepared = true;
        }
    }

    /// <summary>After the natives are loaded: on Linux, the OpenMP runtime's thread limit must be 1.</summary>
    public static void AssertSingleThreaded()
    {
        if (!OperatingSystem.IsLinux() || !NativeLibrary.TryLoad("libgomp.so.1", out IntPtr gomp))
        {
            return;
        }

        if (NativeLibrary.TryGetExport(gomp, "omp_get_thread_limit", out IntPtr export))
        {
            int limit = Marshal.GetDelegateForFunctionPointer<IntFunction>(export)();

            if (limit != 1)
            {
                throw ThreadRefusal($"the OpenMP runtime allows {limit} threads");
            }
        }
    }

    private static void RequireSingleThread()
    {
        string? value = GetNative(ThreadLimitVariable);
        if (value is null)
        {
            SetNative(ThreadLimitVariable, "1");
            value = GetNative(ThreadLimitVariable);
        }

        if (value?.Trim() != "1")
        {
            throw ThreadRefusal($"{ThreadLimitVariable}={value ?? "(unset)"}");
        }
    }

    private static UxcRefusal ThreadRefusal(string found) => new(ExitCode.EnvironmentUnavailable, found,
        $"single-threaded OCR ({ThreadLimitVariable}=1): Tesseract's OpenMP threads make recognition order, and so its results, vary",
        $"unset {ThreadLimitVariable} or set it to 1, or pass --ocr none");

    private static string? GetNative(string name)
    {
        if (OperatingSystem.IsWindows())
        {
            return Environment.GetEnvironmentVariable(name);
        }

        IntPtr namePtr = Marshal.StringToCoTaskMemUTF8(name);
        try
        {
            IntPtr value = Marshal.GetDelegateForFunctionPointer<GetEnv>(LibC("getenv"))(namePtr);

            return value == IntPtr.Zero ? null : Marshal.PtrToStringUTF8(value);
        }
        finally
        {
            Marshal.FreeCoTaskMem(namePtr);
        }
    }

    private static void SetNative(string name, string value)
    {
        Environment.SetEnvironmentVariable(name, value);
        if (OperatingSystem.IsWindows())
        {
            return;
        }

        IntPtr namePtr = Marshal.StringToCoTaskMemUTF8(name), valuePtr = Marshal.StringToCoTaskMemUTF8(value);
        try
        {
            int result = Marshal.GetDelegateForFunctionPointer<SetEnv>(LibC("setenv"))(namePtr, valuePtr, 1);

            if (result != 0)
            {
                throw ThreadRefusal($"setenv({name}) failed");
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(namePtr);
            Marshal.FreeCoTaskMem(valuePtr);
        }
    }

    private static IntPtr ResolveLibDl(string name, Assembly assembly, DllImportSearchPath? path) =>
        name == "libdl" && NativeLibrary.TryLoad("libdl.so.2", out IntPtr handle) ? handle : IntPtr.Zero;

    // A directory whose x64/ holds the loader's file names, linked to the installed libraries.
    private static string LinuxSearchPath()
    {
        List<(string Link, string Target)> links = [];
        foreach ((string link, string[] installed) in LinuxLibraries)
        {
            string? target = installed
                .SelectMany(file => LinuxLibraryDirectories.Select(dir => Path.Combine(dir, file)))
                .FirstOrDefault(File.Exists);
            if (target is null)
            {
                throw new UxcRefusal(ExitCode.EnvironmentUnavailable,
                    $"no {string.Join(" or ", installed)} in {string.Join(", ", LinuxLibraryDirectories)}",
                    "the Tesseract and Leptonica libraries pinned in tools/tessdata-version.json (linuxPackages)",
                    "install those packages with apt-get (see docs/dependencies.md), or pass --ocr none");
            }

            links.Add((link, target));
        }

        string root = Path.Combine(Path.GetTempPath(), $"uxc-ocr-natives-{Environment.ProcessId}");
        string x64 = Path.Combine(root, "x64");
        Directory.CreateDirectory(x64);
        foreach ((string link, string target) in links)
        {
            string path = Path.Combine(x64, link);
            if (File.Exists(path) || Directory.Exists(path))
            {
                File.Delete(path);
            }

            File.CreateSymbolicLink(path, target);
        }

        return root;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int IntFunction();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetEnv(IntPtr name);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate int SetEnv(IntPtr name, IntPtr value, int overwrite);

    // The C library's export (glibc's libc.so is a linker script, so the soname is loaded).
    private static IntPtr LibC(string export) =>
        NativeLibrary.GetExport(NativeLibrary.Load(OperatingSystem.IsMacOS() ? "libSystem.dylib" : "libc.so.6"), export);
}
