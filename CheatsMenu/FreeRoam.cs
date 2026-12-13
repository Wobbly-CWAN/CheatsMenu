namespace CheatsMenu
{
    /// <summary>Free roam: a world that isn't arcade, the arcade lobby or the main menu (house interiors, Space and mission scenes count).</summary>
    internal static class FreeRoam
    {
        internal static bool Now()
        {
            var gi = UnitySingleton<GameInstance>.GetRawInstance();
            if (!gi) return false;
            var scene = gi.GetActiveLoadScene();
            if (scene == LoadScene.MainMenu || scene == LoadScene.Arcade_Lobby || scene == LoadScene.Invaild) return false;
            var arcade = UnitySingleton<ArcadeInstance>.GetRawInstance();
            var lobby = arcade ? arcade.GetLobbyInstance() : null;
            return !lobby || lobby.GetArcadeMode() == ArcadeMode.None;
        }
    }
}
