using System.Runtime.InteropServices;

namespace Ferrum.Csv;

internal sealed class FerrumCancelHandle : SafeHandle
{
    public FerrumCancelHandle(nint handle)
        : base(nint.Zero, ownsHandle: true)
    {
        SetHandle(handle);
    }

    public override bool IsInvalid => handle == nint.Zero;

    protected override bool ReleaseHandle()
    {
        NativeMethods.ferrum_csv_cancel_destroy(handle);
        return true;
    }
}
