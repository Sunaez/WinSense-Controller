using System.Runtime.InteropServices;
using System.Security.Principal;

namespace WinSense.Service.Tests;

static class TestPc
{
    /// <summary>Wine runs most of these tests on Linux, but leaves out a few Windows features.</summary>
    public static bool IsWine { get; } = NativeLibrary.TryGetExport(NativeLibrary.Load("ntdll.dll"), "wine_get_version", out _);

    public static bool IsAdministrator { get; } = new WindowsPrincipal(WindowsIdentity.GetCurrent()).IsInRole(WindowsBuiltInRole.Administrator);
}
