using System;

namespace ScpBots.Core
{
    public enum BotDifficulty
    {
        Easy,
        Normal,
        Hard,
        Expert,
    }

    /// <summary>Parâmetros de habilidade, no estilo dos níveis de bot do CS.</summary>
    public sealed class DifficultyProfile
    {
        /// <summary>Tempo entre ver o inimigo e começar a atirar (s).</summary>
        public float ReactionTime;
        /// <summary>Erro máximo de mira (graus). Diminui enquanto o bot acompanha o alvo.</summary>
        public float AimError;
        /// <summary>Velocidade máxima de giro da câmera (graus/s).</summary>
        public float TurnSpeed;
        /// <summary>Campo de visão (graus).</summary>
        public float Fov;
        /// <summary>Alcance da visão (m).</summary>
        public float ViewRange;
        /// <summary>Chance de mirar na cabeça em vez do peito.</summary>
        public float HeadshotChance;
        /// <summary>Tiros por rajada antes de uma pausa curta (controle de spray).</summary>
        public int BurstShots;
        /// <summary>Pausa entre rajadas (s).</summary>
        public float BurstPause;
        /// <summary>Quanto tempo persegue a última posição vista do inimigo (s).</summary>
        public float ChaseTime;
        /// <summary>Distância de "ouvir" inimigos fora do campo de visão (m).</summary>
        public float HearingRange;

        public static DifficultyProfile For(BotDifficulty d)
        {
            switch (d)
            {
                case BotDifficulty.Easy:
                    return new DifficultyProfile { ReactionTime = 0.9f, AimError = 9f, TurnSpeed = 160f, Fov = 90f, ViewRange = 25f, HeadshotChance = 0f, BurstShots = 2, BurstPause = 0.55f, ChaseTime = 4f, HearingRange = 3f };
                case BotDifficulty.Hard:
                    return new DifficultyProfile { ReactionTime = 0.3f, AimError = 2.5f, TurnSpeed = 420f, Fov = 130f, ViewRange = 60f, HeadshotChance = 0.3f, BurstShots = 5, BurstPause = 0.25f, ChaseTime = 10f, HearingRange = 7f };
                case BotDifficulty.Expert:
                    return new DifficultyProfile { ReactionTime = 0.15f, AimError = 1f, TurnSpeed = 720f, Fov = 150f, ViewRange = 80f, HeadshotChance = 0.6f, BurstShots = 8, BurstPause = 0.15f, ChaseTime = 15f, HearingRange = 10f };
                default:
                    return new DifficultyProfile { ReactionTime = 0.55f, AimError = 5f, TurnSpeed = 260f, Fov = 110f, ViewRange = 40f, HeadshotChance = 0.1f, BurstShots = 3, BurstPause = 0.35f, ChaseTime = 7f, HearingRange = 5f };
            }
        }

        public static bool TryParse(string text, out BotDifficulty difficulty)
        {
            switch ((text ?? string.Empty).Trim().ToLowerInvariant())
            {
                case "0": case "easy": case "facil": case "fácil": difficulty = BotDifficulty.Easy; return true;
                case "1": case "normal": difficulty = BotDifficulty.Normal; return true;
                case "2": case "hard": case "dificil": case "difícil": difficulty = BotDifficulty.Hard; return true;
                case "3": case "expert": difficulty = BotDifficulty.Expert; return true;
                default: return Enum.TryParse(text, true, out difficulty);
            }
        }
    }
}
