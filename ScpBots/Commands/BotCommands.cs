using System;
using System.Linq;
using System.Text;
using CommandSystem;
using PlayerRoles;
using ScpBots.Ai;
using ScpBots.Core;

namespace ScpBots.Commands
{
    /// <summary>Base comum: checa plugin ligado e permissão de RA.</summary>
    public abstract class BotCommandBase : ICommand
    {
        public abstract string Command { get; }
        public virtual string[] Aliases => Array.Empty<string>();
        public abstract string Description { get; }

        public bool Execute(ArraySegment<string> arguments, ICommandSender sender, out string response)
        {
            if (Plugin.Instance == null || Plugin.Instance.Config == null || !Plugin.Instance.Config.IsEnabled)
            {
                response = "ScpBots não está habilitado.";
                return false;
            }
            if (!sender.CheckPermission(PlayerPermissions.PlayersManagement, out response))
                return false;
            return Run(arguments, out response);
        }

        protected abstract bool Run(ArraySegment<string> args, out string response);
    }

    /// <summary>bot_add [quantidade] [easy|normal|hard|expert] [nome]</summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    public sealed class BotAddCommand : BotCommandBase
    {
        public override string Command => "bot_add";
        public override string Description => "Adiciona bots: bot_add [quantidade] [easy|normal|hard|expert] [nome]";

        protected override bool Run(ArraySegment<string> args, out string response)
        {
            int count = 1;
            BotDifficulty? difficulty = null;
            string name = null;
            foreach (string arg in args)
            {
                if (int.TryParse(arg, out int n) && n > 0)
                    count = Math.Min(n, 32);
                else if (DifficultyProfile.TryParse(arg, out BotDifficulty d))
                    difficulty = d;
                else
                    name = name == null ? arg : name + " " + arg;
            }
            if (name != null)
                count = 1;

            int added = 0;
            for (int i = 0; i < count; i++)
            {
                if (BotManager.Add(difficulty, name) != null)
                    added++;
            }
            response = $"{added} bot(s) adicionado(s) ({difficulty ?? BotManager.DefaultDifficulty}). Eles entram como espectadores e nascem no início do round ou na próxima onda.";
            return added > 0;
        }
    }

    /// <summary>bot_kick [nome|id|all]</summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    public sealed class BotKickCommand : BotCommandBase
    {
        public override string Command => "bot_kick";
        public override string Description => "Remove bots: bot_kick [nome|id|all] (sem argumento = todos)";

        protected override bool Run(ArraySegment<string> args, out string response)
        {
            string query = string.Join(" ", args).Trim();
            if (query.Length == 0 || query.Equals("all", StringComparison.OrdinalIgnoreCase))
            {
                int quota = BotManager.Quota;
                BotManager.Quota = 0; // como no CS: bot_kick zera a quota para eles não voltarem
                response = $"{BotManager.RemoveAll()} bot(s) removido(s)." + (quota > 0 ? " bot_quota foi para 0." : "");
                return true;
            }

            BotController bot = BotManager.Find(query);
            if (bot == null)
            {
                response = $"Nenhum bot com \"{query}\".";
                return false;
            }
            string nick = bot.Hub.nicknameSync.MyNick;
            BotManager.Remove(bot);
            response = $"{nick} removido.";
            return true;
        }
    }

    /// <summary>bot_quota [n]</summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    public sealed class BotQuotaCommand : BotCommandBase
    {
        public override string Command => "bot_quota";
        public override string Description => "Bots + jogadores = n (humano entra, bot sai). bot_quota 0 desliga. Sem argumento mostra o valor.";

        protected override bool Run(ArraySegment<string> args, out string response)
        {
            if (args.Count == 0)
            {
                response = $"bot_quota = {BotManager.Quota} (bots: {BotManager.Bots.Count}, jogadores: {BotManager.RealPlayerCount()})";
                return true;
            }
            if (!int.TryParse(args.At(0), out int quota) || quota < 0 || quota > 100)
            {
                response = "Uso: bot_quota <0-100>";
                return false;
            }
            BotManager.Quota = quota;
            BotManager.Balance();
            response = $"bot_quota = {quota}. Bots agora: {BotManager.Bots.Count}.";
            return true;
        }
    }

    /// <summary>bot_difficulty [easy|normal|hard|expert]</summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    public sealed class BotDifficultyCommand : BotCommandBase
    {
        public override string Command => "bot_difficulty";
        public override string Description => "Dificuldade de todos os bots: bot_difficulty <easy|normal|hard|expert> (ou 0-3)";

        protected override bool Run(ArraySegment<string> args, out string response)
        {
            if (args.Count == 0)
            {
                response = $"bot_difficulty = {BotManager.DefaultDifficulty}";
                return true;
            }
            if (!DifficultyProfile.TryParse(args.At(0), out BotDifficulty d))
            {
                response = "Uso: bot_difficulty <easy|normal|hard|expert>";
                return false;
            }
            BotManager.SetDifficultyForAll(d);
            response = $"bot_difficulty = {d} ({BotManager.Bots.Count} bot(s) atualizados).";
            return true;
        }
    }

    /// <summary>bot_list</summary>
    [CommandHandler(typeof(RemoteAdminCommandHandler))]
    [CommandHandler(typeof(GameConsoleCommandHandler))]
    public sealed class BotListCommand : BotCommandBase
    {
        public override string Command => "bot_list";
        public override string Description => "Lista os bots: id, nome, classe, dificuldade e estado da IA.";

        protected override bool Run(ArraySegment<string> args, out string response)
        {
            StringBuilder sb = new StringBuilder();
            sb.AppendLine($"bot_quota = {BotManager.Quota} | dificuldade padrão = {BotManager.DefaultDifficulty} | {BotManager.Bots.Count} bot(s)");
            foreach (BotController bot in BotManager.Bots.Where(b => b != null && b.Hub != null).OrderBy(b => b.Hub.PlayerId))
            {
                ReferenceHub hub = bot.Hub;
                sb.AppendLine($"  [{hub.PlayerId}] {hub.nicknameSync.MyNick} | {hub.GetRoleId()} | {bot.Difficulty} | {bot.State}");
            }
            response = sb.ToString();
            return true;
        }
    }
}
