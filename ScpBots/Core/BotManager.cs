using System.Collections.Generic;
using System.Linq;
using CentralAuth;
using Logger = LabApi.Features.Console.Logger;
using MEC;
using Mirror;
using NetworkManagerUtils.Dummies;
using PlayerRoles;
using ScpBots.Ai;
using UnityEngine;

namespace ScpBots.Core
{
    /// <summary>
    /// Cria e remove os bots (dummies nativos do jogo) e mantém a quota, como o bot_quota do CS.
    /// Os dummies entram no sorteio de classes do round e nas ondas de respawn como jogadores normais.
    /// </summary>
    public static class BotManager
    {
        private static readonly Dictionary<ReferenceHub, BotController> Registry = new Dictionary<ReferenceHub, BotController>();

        public static IReadOnlyCollection<BotController> Bots => Registry.Values;

        public static int Quota { get; set; }

        public static BotDifficulty DefaultDifficulty { get; set; } = BotDifficulty.Normal;

        private static Config Config => Plugin.Instance.Config;

        public static bool IsBot(ReferenceHub hub) => hub != null && Registry.ContainsKey(hub);

        public static bool TryGet(ReferenceHub hub, out BotController bot)
        {
            bot = null;
            return hub != null && Registry.TryGetValue(hub, out bot);
        }

        public static BotController Add(BotDifficulty? difficulty = null, string name = null)
        {
            if (!NetworkServer.active || NetworkManager.singleton == null)
                return null;

            string nick = Config.NameTag + (string.IsNullOrWhiteSpace(name) ? PickName() : name.Trim());
            ReferenceHub hub = DummyUtils.SpawnDummy(nick);
            if (hub == null)
            {
                Logger.Error("ScpBots: DummyUtils.SpawnDummy retornou null.");
                return null;
            }

            BotController bot = hub.gameObject.AddComponent<BotController>();
            bot.Init(hub, difficulty ?? DefaultDifficulty);
            Registry[hub] = bot;
            return bot;
        }

        public static void Remove(BotController bot)
        {
            if (bot == null)
                return;
            ReferenceHub hub = bot.Hub;
            Registry.Remove(hub);
            if (hub != null && hub.gameObject != null)
                NetworkServer.Destroy(hub.gameObject);
        }

        public static int RemoveAll()
        {
            List<BotController> all = Registry.Values.ToList();
            foreach (BotController bot in all)
                Remove(bot);
            Registry.Clear();
            return all.Count;
        }

        /// <summary>Chamado pelo próprio BotController quando o objeto do dummy é destruído.</summary>
        internal static void Unregister(ReferenceHub hub)
        {
            if (hub != null)
                Registry.Remove(hub);
        }

        internal static void Clear() => Registry.Clear();

        public static int RealPlayerCount()
        {
            int n = 0;
            foreach (ReferenceHub hub in ReferenceHub.AllHubs)
            {
                if (hub.Mode == ClientInstanceMode.ReadyClient)
                    n++;
            }
            return n;
        }

        /// <summary>bots + humanos = quota. Remove primeiro bots mortos/espectadores.</summary>
        public static void Balance()
        {
            if (Quota <= 0 || !NetworkServer.active)
                return;

            int wanted = Mathf.Max(0, Quota - RealPlayerCount());
            int current = Registry.Count;

            for (int i = current; i < wanted; i++)
            {
                if (Add() == null)
                    break;
            }

            if (current > wanted)
            {
                IEnumerable<BotController> victims = Registry.Values
                    .OrderBy(b => b.Hub != null && b.Hub.IsAlive() ? 1 : 0)
                    .Take(current - wanted)
                    .ToList();
                foreach (BotController bot in victims)
                    Remove(bot);
            }
        }

        public static void BalanceSoon(float delay = 1f) => Timing.CallDelayed(delay, Balance);

        public static void SetDifficultyForAll(BotDifficulty difficulty)
        {
            DefaultDifficulty = difficulty;
            foreach (BotController bot in Registry.Values)
                bot.SetDifficulty(difficulty);
        }

        public static BotController Find(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
                return null;
            if (int.TryParse(query, out int id))
            {
                BotController byId = Registry.Values.FirstOrDefault(b => b.Hub != null && b.Hub.PlayerId == id);
                if (byId != null)
                    return byId;
            }
            string q = query.ToLowerInvariant();
            return Registry.Values.FirstOrDefault(b => b.Hub != null && b.Hub.nicknameSync.MyNick.ToLowerInvariant().Contains(q));
        }

        private static string PickName()
        {
            HashSet<string> used = new HashSet<string>(Registry.Keys.Where(h => h != null).Select(h => h.nicknameSync.MyNick));
            List<string> free = (Config.Names ?? new List<string>())
                .Where(n => !string.IsNullOrWhiteSpace(n) && !used.Contains(Config.NameTag + n))
                .ToList();
            if (free.Count > 0)
                return free[Random.Range(0, free.Count)];

            int i = Registry.Count + 1;
            while (used.Contains(Config.NameTag + "Bot " + i))
                i++;
            return "Bot " + i;
        }
    }
}
