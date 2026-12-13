namespace CheatsMenu
{
    /// <summary>Which main world the game is in. LoadScene.Space (10) doesn't exist before 1.0, so there InSpace is simply false.</summary>
    internal static class Where
    {
        internal static bool InSpace()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            return gi && gi.GetActiveLoadScene() == LoadScene.Space;
        }

        internal static bool OnIsland()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            return gi && gi.GetActiveLoadScene() == LoadScene.WobblyIsland;
        }
    }
}
