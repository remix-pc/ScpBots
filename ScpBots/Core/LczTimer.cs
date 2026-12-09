using LightContainmentZoneDecontamination;

namespace ScpBots.Core
{
    /// <summary>
    /// Quanto falta para a descontaminação da LCZ, lido do DecontaminationController do jogo:
    /// tempo da fase Final (TimeTrigger, já convertido para segundos no Start do controller) menos o tempo do round.
    /// </summary>
    public static class LczTimer
    {
        /// <summary>Segundos até a descontaminação; 0 se já começou; float.MaxValue se desligada ou round não começou.</summary>
        public static float SecondsUntilDecontamination()
        {
            DecontaminationController dc = DecontaminationController.Singleton;
            if (dc == null)
                return float.MaxValue;
            if (dc.IsDecontaminating || dc.DecontaminationOverride == DecontaminationController.DecontaminationStatus.Forced)
                return 0f;
            if (dc.DecontaminationOverride == DecontaminationController.DecontaminationStatus.Disabled || dc.RoundStartTime <= 0.0)
                return float.MaxValue;

            DecontaminationController.DecontaminationPhase[] phases = dc.DecontaminationPhases;
            if (phases == null)
                return float.MaxValue;
            foreach (DecontaminationController.DecontaminationPhase phase in phases)
            {
                if (phase.Function == DecontaminationController.DecontaminationPhase.PhaseFunction.Final)
                    return System.Math.Max(0f, phase.TimeTrigger - (float)DecontaminationController.GetServerTime);
            }
            return float.MaxValue;
        }

        /// <summary>Hora de sair da LCZ (e de não entrar nela).</summary>
        public static bool ShouldAvoidLcz()
        {
            return SecondsUntilDecontamination() <= Plugin.Instance.Config.LczEvacuateSeconds;
        }
    }
}
