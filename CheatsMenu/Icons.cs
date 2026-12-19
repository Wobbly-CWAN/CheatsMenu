using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// The icons on the Cheats pages: the game's own map icons, by sprite name. Made once here, never in a menu build. The
    /// "Minimap Icons_" ones are on every game version Cheats supports (0.9.6.5 has no rocket, and no Space to travel to);
    /// the "Space Minimap Icons_" ones are from 1.0 on. In Space the island's map icons aren't loaded, so rows there use the
    /// Space set where it has a fitting one (<see cref="Here"/>).
    /// </summary>
    internal static class Icons
    {
        internal static readonly ModIcon Teleport = ModIcon.Game("Minimap Icons_Waypoint");
        internal static readonly ModIcon Rocket = ModIcon.Game("Minimap Icons_Rocket");
        internal static readonly ModIcon SpaceRocket = ModIcon.Game("Space Minimap Icons_Rocket");
        internal static readonly ModIcon Money = ModIcon.Game("Minimap Icons_Bank");
        internal static readonly ModIcon SpaceMoney = ModIcon.Game("Space Minimap Icons_ATM");
        internal static readonly ModIcon Unlock = ModIcon.Game("Minimap Icons_Keys");
        internal static readonly ModIcon Clothes = ModIcon.Game("Minimap Icons_Clothes");
        internal static readonly ModIcon SpaceClothes = ModIcon.Game("Space Minimap Icons_Space Wardrobe");
        internal static readonly ModIcon Vehicles = ModIcon.Game("Minimap Icons_VehicleShop");
        internal static readonly ModIcon SpaceShips = ModIcon.Game("Space Minimap Icons_ShipShop");
        internal static readonly ModIcon Spawn = ModIcon.Game("Minimap Icons_Present");
        internal static readonly ModIcon Noclip = ModIcon.Game("Minimap Icons_Perfect Parachutes");
        internal static readonly ModIcon Speed = ModIcon.Game("Minimap Icons_Race");
        internal static readonly ModIcon SpaceSpeed = ModIcon.Game("Space Minimap Icons_Race");
        internal static readonly ModIcon Jump = ModIcon.Game("Minimap Icons_Jelly");
        internal static readonly ModIcon Clear = ModIcon.Game("Minimap Icons_Garbage");
        internal static readonly ModIcon Time = ModIcon.Game("Dream UI_Clock Face");
        internal static readonly ModIcon Weather = ModIcon.Game("Weather Machine_Icon_Storm");
        internal static readonly ModIcon Sunny = ModIcon.Game("Weather Machine_Icon_Sunny");
        internal static readonly ModIcon Rain = ModIcon.Game("Weather Machine_Icon_Rain");
        internal static readonly ModIcon Snow = ModIcon.Game("Weather Machine_Icon_Snow");
        internal static readonly ModIcon Fog = ModIcon.Game("Weather Machine_Icon_Fog");

        /// <summary>The Space icon in Space, else the island's.</summary>
        internal static ModIcon Here(ModIcon island, ModIcon space) => space != null && Where.InSpace() ? space : island;

        /// <summary>A weather's icon by the words in its name ("Thunderstorm", "Heavy rain"); the storm icon for one it can't place.</summary>
        internal static ModIcon ForWeather(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("storm") || n.Contains("thunder") || n.Contains("lightning")) return Weather;
            if (n.Contains("snow") || n.Contains("blizzard")) return Snow;
            if (n.Contains("fog") || n.Contains("mist")) return Fog;
            if (n.Contains("rain") || n.Contains("drizzle") || n.Contains("shower")) return Rain;
            if (n.Contains("sun") || n.Contains("clear") || n.Contains("default") || n.Contains("normal")) return Sunny;
            return Weather;
        }
    }
}
