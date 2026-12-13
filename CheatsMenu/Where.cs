using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// Which main world the game is in: the toolkit's announced world, so both read false during a loading screen.
    /// There's no Space before 1.0, so there InSpace is simply false.
    /// </summary>
    internal static class Where
    {
        internal static bool InSpace() => ModWorld.Kind == WorldKind.Space;

        internal static bool OnIsland() => ModWorld.Kind == WorldKind.Island;
    }
}
