using PlayerRoles;

namespace ScpBots.Core
{
    /// <summary>
    /// Quem é inimigo de quem, pelas facções do próprio jogo:
    /// Cientista + Guarda + MTF = FoundationStaff; Class-D + Chaos = FoundationEnemy; SCPs = SCP.
    /// Bots nunca consideram aliado como alvo, mesmo com friendly fire ligado.
    /// </summary>
    public static class Teams
    {
        /// <summary>O bot só luta se for humano de um dos dois lados.</summary>
        public static bool IsCombatant(ReferenceHub hub)
        {
            Faction f = hub.GetFaction();
            return f == Faction.FoundationStaff || f == Faction.FoundationEnemy;
        }

        public static bool IsEnemy(ReferenceHub bot, ReferenceHub other)
        {
            if (bot == null || other == null || bot == other)
                return false;
            if (!bot.IsAlive() || !other.IsAlive())
                return false;

            Faction mine = bot.GetFaction();
            Faction theirs = other.GetFaction();
            if (mine != Faction.FoundationStaff && mine != Faction.FoundationEnemy)
                return false;

            switch (theirs)
            {
                case Faction.SCP:
                case Faction.Flamingos:
                    return true;
                case Faction.FoundationStaff:
                case Faction.FoundationEnemy:
                    return theirs != mine;
                default:
                    return false; // Tutorial e afins: ignorados.
            }
        }

        public static bool IsAlly(ReferenceHub bot, ReferenceHub other)
        {
            if (bot == null || other == null || bot == other || !other.IsAlive())
                return false;
            return bot.GetFaction() == other.GetFaction();
        }
    }
}
