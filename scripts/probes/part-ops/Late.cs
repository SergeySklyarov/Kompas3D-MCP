using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

namespace PartOpsProbe;

/// <summary>IDispatch access for the member the installed interop does not declare.</summary>
/// <remarks>The probe is isolated; the product will need a typed twin. Using the object's own
/// GetIDsOfNames keeps "the wrapper lacks it" apart from "the running object lacks it".</remarks>
internal static class Late
{
    private const ushort DispatchMethod = 1;
    private const ushort DispatchPropertyGet = 2;
    private const ushort DispatchPropertyPut = 4;
    private const int DispidPropertyPut = unchecked((int)0xFFFFFFFD);
    private const short VtEmpty = 0;
    private const short VtI4 = 3;
    private const short VtR8 = 5;
    private const short VtBstr = 8;
    private const short VtBool = 11;
    private const short VtUnknown = 13;

    [ComImport]
    [Guid("00020400-0000-0000-C000-000000000046")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IDispatchNative
    {
        void GetTypeInfoCount(out uint count);

        void GetTypeInfo(uint index, int locale, [MarshalAs(UnmanagedType.Interface)] out ITypeInfo typeInfo);

        void GetIDsOfNames(
            ref Guid interfaceIdentifier,
            [MarshalAs(UnmanagedType.LPArray, ArraySubType = UnmanagedType.LPWStr, SizeParamIndex = 2)]
            string[] names,
            uint nameCount,
            int locale,
            [MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 2)] int[] dispatchIds);

        void Invoke(
            int dispatchId,
            ref Guid interfaceIdentifier,
            int locale,
            ushort flags,
            ref DispParams parameters,
            [MarshalAs(UnmanagedType.Struct)] out object? result,
            IntPtr exceptionInfo,
            IntPtr argumentError);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DispParams
    {
        public IntPtr Arguments;
        public IntPtr NamedArguments;
        public int ArgumentCount;
        public int NamedArgumentCount;
    }

    public static object? Get(object comObject, string name)
    {
        var dispatch = Dispatch(comObject);
        var dispid = Id(comObject, name);
        var iid = Guid.Empty;
        var parameters = new DispParams();
        dispatch.Invoke(dispid, ref iid, 0, DispatchPropertyGet, ref parameters, out var result,
            IntPtr.Zero, IntPtr.Zero);
        return result;
    }

    public static object? GetWithArgs(object comObject, string name, params object?[] args)
    {
        var dispatch = Dispatch(comObject);
        var dispid = Id(comObject, name);
        var iid = Guid.Empty;
        var block = BuildArguments(args);
        try
        {
            var parameters = new DispParams
            {
                Arguments = block,
                NamedArguments = IntPtr.Zero,
                ArgumentCount = args.Length,
                NamedArgumentCount = 0,
            };
            dispatch.Invoke(dispid, ref iid, 0, DispatchPropertyGet, ref parameters, out var result,
                IntPtr.Zero, IntPtr.Zero);
            return result;
        }
        finally
        {
            FreeArguments(block, args.Length);
        }
    }

    public static void Set(object comObject, string name, object? value)
    {
        var dispatch = Dispatch(comObject);
        var dispid = Id(comObject, name);
        var iid = Guid.Empty;
        var block = BuildArguments([value]);
        var named = Marshal.AllocHGlobal(4);
        try
        {
            Marshal.WriteInt32(named, DispidPropertyPut);
            var parameters = new DispParams
            {
                Arguments = block,
                NamedArguments = named,
                ArgumentCount = 1,
                NamedArgumentCount = 1,
            };
            dispatch.Invoke(dispid, ref iid, 0, DispatchPropertyPut, ref parameters, out _,
                IntPtr.Zero, IntPtr.Zero);
        }
        finally
        {
            FreeArguments(block, 1);
            Marshal.FreeHGlobal(named);
        }
    }

    public static object? Call(object comObject, string name, params object?[] args)
    {
        var dispatch = Dispatch(comObject);
        var dispid = Id(comObject, name);
        var iid = Guid.Empty;
        var block = BuildArguments(args);
        try
        {
            var parameters = new DispParams
            {
                Arguments = block,
                NamedArguments = IntPtr.Zero,
                ArgumentCount = args.Length,
                NamedArgumentCount = 0,
            };
            dispatch.Invoke(dispid, ref iid, 0, DispatchMethod, ref parameters, out var result,
                IntPtr.Zero, IntPtr.Zero);
            return result;
        }
        finally
        {
            FreeArguments(block, args.Length);
        }
    }

    private static IntPtr BuildArguments(IReadOnlyList<object?> args)
    {
        if (args.Count == 0)
        {
            return IntPtr.Zero;
        }

        var block = Marshal.AllocHGlobal(16 * args.Count);
        for (var i = 0; i < args.Count; i++)
        {
            WriteVariant(block + (16 * (args.Count - 1 - i)), args[i]);
        }

        return block;
    }

    private static void WriteVariant(IntPtr target, object? value)
    {
        for (var offset = 0; offset < 16; offset += 8)
        {
            Marshal.WriteIntPtr(target, offset, IntPtr.Zero);
        }

        switch (value)
        {
            case null:
                Marshal.WriteInt16(target, VtEmpty);
                return;
            case bool flag:
                Marshal.WriteInt16(target, VtBool);
                Marshal.WriteInt16(target, 8, flag ? (short)-1 : (short)0);
                return;
            case int number:
                Marshal.WriteInt16(target, VtI4);
                Marshal.WriteInt32(target, 8, number);
                return;
            case short small:
                Marshal.WriteInt16(target, VtI4);
                Marshal.WriteInt32(target, 8, small);
                return;
            case double real:
                Marshal.WriteInt16(target, VtR8);
                Marshal.WriteInt64(target, 8, BitConverter.DoubleToInt64Bits(real));
                return;
            case string text:
                Marshal.WriteInt16(target, VtBstr);
                Marshal.WriteIntPtr(target, 8, Marshal.StringToBSTR(text));
                return;
            default:
                var pointer = Marshal.GetIUnknownForObject(value);
                Marshal.WriteInt16(target, VtUnknown);
                Marshal.WriteIntPtr(target, 8, pointer);
                return;
        }
    }

    private static void FreeArguments(IntPtr block, int count)
    {
        if (block == IntPtr.Zero)
        {
            return;
        }

        for (var i = 0; i < count; i++)
        {
            VariantClear(block + (16 * i));
        }

        Marshal.FreeHGlobal(block);
    }

    private static int Id(object comObject, string name)
    {
        var dispatch = Dispatch(comObject);
        var iid = Guid.Empty;
        var ids = new int[1];
        dispatch.GetIDsOfNames(ref iid, [name], 1, 0, ids);
        return ids[0];
    }

    private static IDispatchNative Dispatch(object comObject)
    {
        if (comObject is IDispatchNative direct)
        {
            return direct;
        }

        var unknown = IntPtr.Zero;
        var dispatchPointer = IntPtr.Zero;
        try
        {
            unknown = Marshal.GetIUnknownForObject(comObject);
            var iid = typeof(IDispatchNative).GUID;
            if (Marshal.QueryInterface(unknown, iid, out dispatchPointer) != 0 || dispatchPointer == IntPtr.Zero)
            {
                throw new COMException("Объект не отвечает на QueryInterface(IDispatch)");
            }

            return (IDispatchNative)Marshal.GetObjectForIUnknown(dispatchPointer);
        }
        finally
        {
            if (dispatchPointer != IntPtr.Zero)
            {
                Marshal.Release(dispatchPointer);
            }

            if (unknown != IntPtr.Zero)
            {
                Marshal.Release(unknown);
            }
        }
    }

    [DllImport("oleaut32.dll", PreserveSig = true)]
    private static extern int VariantClear(IntPtr variant);
}
