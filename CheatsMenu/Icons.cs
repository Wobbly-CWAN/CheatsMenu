using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// The icons on the Cheats pages: the game's own map icons, by sprite name. Made once here, never in a menu build. The
    /// "Minimap Icons_" ones are on every game version Cheats supports (0.9.6.5 has no rocket, and no Space to travel to);
    /// the "Space Minimap Icons_" ones are from 1.0 on and only loaded in Space. In Space, rows use the Space set where it has a
    /// fitting one, to match the Space map (<see cref="Here"/>); the island's stay loaded there too (1.2, 2026-12-19 laptop run).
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
        // The time and weather pictures of the minimap's clock (the weather machine's are only loaded while it's open).
        // 0.9.6.5 has no moon: the to-do list's clock stands in there.
        internal static readonly ModIcon Moon = ModIcon.Game("Minimap_Weather_Moon");
        internal static readonly ModIcon Clock = ModIcon.Game("To Do List Icons_Clock");
        internal static readonly ModIcon Weather = ModIcon.Game("Minimap_Weather_Thunder");
        internal static readonly ModIcon Sunny = ModIcon.Game("Minimap_Weather_Sunny");
        internal static readonly ModIcon Rain = ModIcon.Game("Minimap_Weather_Rain");
        internal static readonly ModIcon Snow = ModIcon.Game("Minimap_Weather_Snow");
        internal static readonly ModIcon Fog = ModIcon.Game("Minimap_Weather_Fog");
        internal static readonly ModIcon FogRain = ModIcon.Game("Minimap_Weather_Fogandrain");

        /// <summary>The time of day row's icon: the moon where the game has one, else the clock.</summary>
        internal static ModIcon Time => Moon.Sprite ? Moon : Clock;

        /// <summary>The Tab menu's top-level "Cheats" entry: a wizard hat (wardrobe icons are loaded on the main menu and in worlds).
        /// Not picked through First: that reads the sprite, and at registration no game sprite is loaded yet.</summary>
        internal static readonly ModIcon Root = ModIcon.Game("Wardrobe Icons_Wizard Hat");

        /// <summary>The Space icon in Space, else the island's.</summary>
        internal static ModIcon Here(ModIcon island, ModIcon space) => space != null && Where.InSpace() ? space : island;

        /// <summary>
        /// A weather's icon by the words in its name ("Thunderstorm", "Heavy rain"); the thunder cloud for one it can't place.
        /// A picture the game hasn't loaded falls back to the next closest one (0.9.6.5 has no plain rain picture loaded).
        /// </summary>
        internal static ModIcon ForWeather(string name)
        {
            string n = (name ?? "").ToLowerInvariant();
            if (n.Contains("storm") || n.Contains("thunder") || n.Contains("lightning")) return First(Weather);
            if (n.Contains("snow") || n.Contains("blizzard")) return First(Snow, Weather);
            if ((n.Contains("fog") || n.Contains("mist")) && n.Contains("rain")) return First(FogRain, Rain, Fog, Weather);
            if (n.Contains("fog") || n.Contains("mist")) return First(Fog, FogRain, Weather);
            if (n.Contains("rain") || n.Contains("drizzle") || n.Contains("shower")) return First(Rain, FogRain, Weather);
            if (n.Contains("sun") || n.Contains("clear") || n.Contains("default") || n.Contains("normal")) return First(Sunny, Weather);
            return First(Weather);
        }

        /// <summary>The first icon the game can draw, else the last one (its slot stays empty and the toolkit logs it once).</summary>
        static ModIcon First(params ModIcon[] icons)
        {
            foreach (var i in icons) if (i.Sprite) return i;
            return icons[icons.Length - 1];
        }
    }
}
