using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;

namespace Ferrum.Csv;

internal static partial class NativeMethods
{
    internal const string Library = "ferrum_csv";

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial uint ferrum_csv_abi_version();

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial void ferrum_csv_abi_layout(FerrumAbiLayout* layout);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial nint ferrum_csv_cancel_create();

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void ferrum_csv_cancel_signal(nint cancel);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static partial void ferrum_csv_cancel_destroy(nint cancel);

    [LibraryImport(Library)]
    [UnmanagedCallConv(CallConvs = [typeof(CallConvCdecl)])]
    internal static unsafe partial int ferrum_csv_scan(
        FerrumScanRequest* request,
        byte* errBuf,
        nuint errBufLen,
        FerrumErrorInfo* errInfo);
}
