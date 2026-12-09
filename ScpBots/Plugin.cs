using System;
using LabApi.Events.Arguments.PlayerEvents;
using LabApi.Events.Handlers;
using LabApi.Features;
using LabApi.Loader.Features.Plugins;
using PlayerRoles;
using ScpBots.Ai;
using ScpBots.Core;
using Logger = LabApi.Features.Console.Logger;

namespace ScpBots
{
    /// <summary>
    /// Bots estilo Counter-Strike para SCP: Secret Laboratory, usando os dummies nativos do jogo.
    /// </summary>
    public sealed class Plugin : Plugin<Config>
    {
        public static Plugin Instance { get; private set; }

        public override string Name => "ScpBots";
        public override string Description => "Bots estilo CS: bot_add, bot_kick, bot_quota, bot_difficulty.";
        public override string Author => "scp-bot";
        public override Version Version => new Version(1, 0, 0);
        public override Version RequiredApiVersion => new Version(LabApiProperties.CompiledVersion);

        public override void Enable()
        {
            Instance = this;
            if (Config == null || !Config.IsEnabled)
            {
                Logger.Warn($"ScpBots {Version} desligado (config nula ou is_enabled: false).");
                return;
            }

            BotManager.Quota = Config.BotQuota;
            BotManager.DefaultDifficulty = Config.DefaultDifficulty;

            ServerEvents.WaitingForPlayers += OnWaitingForPlayers;
            ServerEvents.RoundRestarted += OnRoundRestarted;
            PlayerEvents.Joined += OnJoined;
            PlayerEvents.Left += OnLeft;
            PlayerEvents.ChangingRole += OnChangingRole;
            PlayerEvents.Hurt += OnHurt;

            Logger.Info($"ScpBots {Version} habilitado. Comandos (RA/console): bot_add, bot_kick, bot_quota, bot_difficulty, bot_list");
        }

        public override void Disable()
        {
            ServerEvents.WaitingForPlayers -= OnWaitingForPlayers;
            ServerEvents.RoundRestarted -= OnRoundRestarted;
            PlayerEvents.Joined -= OnJoined;
            PlayerEvents.Left -= OnLeft;
            PlayerEvents.ChangingRole -= OnChangingRole;
            PlayerEvents.Hurt -= OnHurt;
            BotManager.RemoveAll();
            Instance = null;
        }

        private void OnWaitingForPlayers()
        {
            BotManager.Clear();
            BotManager.BalanceSoon(2f);
        }

        private void OnRoundRestarted() => BotManager.RemoveAll();

        private void OnJoined(PlayerJoinedEventArgs ev)
        {
            if (ev.Player != null && !ev.Player.IsDummy)
                BotManager.BalanceSoon(3f); // espera a autenticação (ReadyClient)
        }

        private void OnLeft(PlayerLeftEventArgs ev)
        {
            if (ev.Player != null && !ev.Player.IsDummy)
                BotManager.BalanceSoon();
        }

        /// <summary>Bots só jogam de humano: sorteio de SCP vira Class-D; virar zumbi (049) vira espectador.</summary>
        private void OnChangingRole(PlayerChangingRoleEventArgs ev)
        {
            if (ev.Player == null || !BotManager.IsBot(ev.Player.ReferenceHub))
                return;
            if (ev.NewRole.GetTeam() != Team.SCPs)
                return;

            bool initial = ev.ChangeReason == RoleChangeReason.RoundStart || ev.ChangeReason == RoleChangeReason.LateJoin;
            if (initial && Config.ReplaceScpWithClassD)
                ev.NewRole = RoleTypeId.ClassD;
            else if (ev.ChangeReason != RoleChangeReason.RemoteAdmin)
                ev.NewRole = RoleTypeId.Spectator;
        }

        private void OnHurt(PlayerHurtEventArgs ev)
        {
            if (ev.Player == null || ev.Attacker == null)
                return;
            if (BotManager.TryGet(ev.Player.ReferenceHub, out BotController bot))
                bot.Perception.NotifyAttacked(ev.Attacker.ReferenceHub);
        }
    }
}
