using System.Runtime.InteropServices;

namespace SpeedSetControls.Core.Sim.RailDriver;

/// <summary>
/// Thin wrapper over raildriver64.dll. The library is loaded from an explicit path at run time
/// (so the location is configurable) and only the four functions we need are bound.
/// </summary>
/// <remarks>
/// Two details that matter:
/// <list type="bullet">
/// <item>GetControllerList returns a pointer to memory owned by the DLL. It is read through an
/// <see cref="IntPtr"/> and copied; declaring it as <c>string</c> would make .NET try to free it and crash.</item>
/// <item>The C++ <c>bool</c> argument is one byte, so it is marshalled as I1 rather than the default 4-byte BOOL.</item>
/// </list>
/// raildriver64.dll is 64-bit only, so the process must be 64-bit (the App project targets x64).
/// </remarks>
internal sealed class RailDriverNative : IDisposable
{
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetConnectedFn([MarshalAs(UnmanagedType.I1)] bool connected);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate IntPtr GetControllerListFn();

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate float GetControllerValueFn(int controllerId, int type);

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void SetControllerValueFn(int controllerId, float value);

    private readonly SetConnectedFn _setConnected;
    private readonly GetControllerListFn _getControllerList;
    private readonly GetControllerValueFn _getControllerValue;
    private readonly SetControllerValueFn _setControllerValue;
    private IntPtr _library;

    private RailDriverNative(
        IntPtr library,
        SetConnectedFn setConnected,
        GetControllerListFn getControllerList,
        GetControllerValueFn getControllerValue,
        SetControllerValueFn setControllerValue)
    {
        _library = library;
        _setConnected = setConnected;
        _getControllerList = getControllerList;
        _getControllerValue = getControllerValue;
        _setControllerValue = setControllerValue;
    }

    public static RailDriverNative Load(string path)
    {
        IntPtr library;
        try
        {
            library = NativeLibrary.Load(path);
        }
        catch (BadImageFormatException ex)
        {
            throw new SimBackendException(
                $"'{path}' could not be loaded: wrong bitness. This app is 64-bit and needs raildriver64.dll (from RailWorks\\plugins), not the 32-bit raildriver.dll.",
                ex);
        }
        catch (Exception ex) when (ex is DllNotFoundException or FileNotFoundException)
        {
            throw new SimBackendException($"'{path}' could not be loaded: {ex.Message}", ex);
        }

        try
        {
            return new RailDriverNative(
                library,
                Export<SetConnectedFn>(library, "SetRailDriverConnected"),
                Export<GetControllerListFn>(library, "GetControllerList"),
                Export<GetControllerValueFn>(library, "GetControllerValue"),
                Export<SetControllerValueFn>(library, "SetControllerValue"));
        }
        catch
        {
            NativeLibrary.Free(library);
            throw;
        }
    }

    public void SetRailDriverConnected(bool connected) => _setConnected(connected);

    /// <summary>Raw controller list string, copied out of the DLL's memory. Empty if the sim has no loco loaded.</summary>
    public string GetControllerList()
    {
        var pointer = _getControllerList();
        return pointer == IntPtr.Zero ? string.Empty : Marshal.PtrToStringAnsi(pointer) ?? string.Empty;
    }

    public float GetControllerValue(int controllerId, int type) => _getControllerValue(controllerId, type);

    public void SetControllerValue(int controllerId, float value) => _setControllerValue(controllerId, value);

    public void Dispose()
    {
        if (_library == IntPtr.Zero)
            return;

        NativeLibrary.Free(_library);
        _library = IntPtr.Zero;
    }

    private static T Export<T>(IntPtr library, string name) where T : Delegate
    {
        if (!NativeLibrary.TryGetExport(library, name, out var address))
            throw new SimBackendException($"The DLL does not export '{name}'. Is this really raildriver64.dll?");

        return Marshal.GetDelegateForFunctionPointer<T>(address);
    }
}
