using ModdingToolkit;

namespace CheatsMenu
{
    /// <summary>
    /// The house rules as the toolkit's permission policy: the toolkit's own money command (and anything else asking about these
    /// capabilities) follows this world's Allow changing money and Infinite money. The host asks; no opinion on anything else.
    /// </summary>
    internal static class Policy
    {
        internal static void Init() => ModPermissions.AddPolicy(Plugin.Instance, Answer);

        private static ModVerdict Answer(ModPermissionAsk ask)
        {
            if (!Rules.Loaded) return ModVerdict.Abstain;
            if (ask.Capability == "moddingtoolkit.money"
                && Rules.Unavailable(Rule.AddMoney) == null && Rules.Setting(Rule.AddMoney)?.Value == false)
                return ModVerdict.Deny("Changing money isn't allowed in this world.");
            if (ask.Capability == "moddingtoolkit.money.take"
                && Rules.Unavailable(Rule.InfiniteMoney) == null && Rules.Setting(Rule.InfiniteMoney)?.Value == true)
                return ModVerdict.Deny("Infinite money is on in this world, so money can't go down.");
            return ModVerdict.Abstain;
        }
    }
}
