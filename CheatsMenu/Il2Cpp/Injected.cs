// Game Pass: the mod's MonoBehaviours are injected into IL2CPP (Edition.AddComponent registers them), and Il2CppInterop
// makes their managed side through this pointer constructor.
using System;

namespace CheatsMenu
{
    internal sealed partial class UnlockTicker { public UnlockTicker(IntPtr p) : base(p) { } }
    internal sealed partial class SandboxTicker { public SandboxTicker(IntPtr p) : base(p) { } }
}
