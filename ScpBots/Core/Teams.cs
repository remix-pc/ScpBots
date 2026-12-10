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
        /// <summary>O bot luta se for humano de um dos dois lados ou SCP (com play_as_scp).</summary>
        public static bool IsCombatant(ReferenceHub hub)
        {
            Faction f = hub.GetFaction();
            return f == Faction.FoundationStaff || f == Faction.FoundationEnemy || (f == Faction.SCP && Plugin.Instance.Config.PlayAsScp);
        }

        public static bool IsEnemy(ReferenceHub bot, ReferenceHub other)
        {
            if (bot == null || other == null || bot == other)
                return false;
            if (!bot.IsAlive() || !other.IsAlive())
                return false;

            Faction mine = bot.GetFaction();
            Faction theirs = other.GetFaction();

            // Bot SCP: caça qualquer humano dos dois lados. Tutorial, Flamingos e outros SCPs ficam de fora.
            if (mine == Faction.SCP)
                return theirs == Faction.FoundationStaff || theirs == Faction.FoundationEnemy;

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
