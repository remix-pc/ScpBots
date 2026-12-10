using System.Collections.Generic;
using System.ComponentModel;
using ScpBots.Core;

namespace ScpBots
{
    public sealed class Config
    {
        [Description("Liga ou desliga o plugin.")]
        public bool IsEnabled { get; set; } = true;

        [Description("Mostra logs de depuração da IA.")]
        public bool Debug { get; set; } = false;

        [Description("Como o bot_quota do CS: bots + jogadores reais = quota. Humano entra, um bot sai. 0 = desligado.")]
        public int BotQuota { get; set; } = 0;

        [Description("Dificuldade dos bots novos: Easy, Normal, Hard ou Expert.")]
        public BotDifficulty DefaultDifficulty { get; set; } = BotDifficulty.Normal;

        [Description("Prefixo do nome dos bots.")]
        public string NameTag { get; set; } = "[BOT] ";

        [Description("Nomes sorteados para os bots (sem repetir enquanto houver nomes livres).")]
        public List<string> Names { get; set; } = new List<string>
        {
            "Gabriel", "Lucas", "Matheus", "Pedro", "Rafael", "Bruno", "Thiago", "Felipe",
            "Carla", "Juliana", "Fernanda", "Beatriz", "Larissa", "Camila", "Amanda", "Leticia",
            "Diego", "Rodrigo", "Vinicius", "Gustavo", "Renata", "Patricia", "Eduardo", "Caio",
        };

        [Description("Bots podem ser SCP (sorteio do round, zumbi do SCP-049): caçam humanos e usam as habilidades. SCP-079 vira outro SCP com corpo.")]
        public bool PlayAsScp { get; set; } = true;

        [Description("Se um bot for sorteado como SCP no início do round, vira Class-D. Só vale com play_as_scp: false.")]
        public bool ReplaceScpWithClassD { get; set; } = false;

        [Description("Bots pegam itens do chão.")]
        public bool AllowLooting { get; set; } = true;

        [Description("Distância máxima (m) para o bot ir buscar um item no chão.")]
        public float LootRadius { get; set; } = 14f;

        [Description("Bots abrem portas (respeitando o cartão que carregam).")]
        public bool OpenDoors { get; set; } = true;

        [Description("Bots usam o Micro-HID (raio primário) a curta distância e pegam Micro-HID do chão.")]
        public bool UseMicroHid { get; set; } = true;

        [Description("Bots usam SCP-500 e Adrenalina no meio do combate e da fuga (vida baixa, efeitos graves, correr mais).")]
        public bool UseQuickMedical { get; set; } = true;

        [Description("Bots usam o SCP-914 (Fine) para melhorar o cartão: largam na entrada, ativam e pegam na saída.")]
        public bool UseScp914 { get; set; } = true;

        [Description("Bots pegam doces no SCP-330 (no máximo o limite por vida, nunca o que corta as mãos) e comem só os seguros.")]
        public bool UseScp330 { get; set; } = true;

        [Description("Bots tocam o SCP-1576 (ouvir os espectadores por 30 s) perto de jogadores reais aliados, em momentos calmos.")]
        public bool UseScp1576 { get; set; } = true;

        [Description("Bots largam o SCP-244 ativo durante a fuga para encher o caminho do perseguidor de névoa gelada.")]
        public bool UseScp244 { get; set; } = true;

        [Description("Bots jogam o SCP-2176 no perseguidor em outra sala durante a fuga (apaga a luz e tranca as portas dela por 13 s).")]
        public bool UseScp2176 { get; set; } = true;

        [Description("Bots tomam o SCP-1853 patrulhando (melhora mira, recuo e recarga). Nunca junto do SCP-207/Anti-207, que envenena.")]
        public bool UseScp1853 { get; set; } = true;

        [Description("Bots usam o SCP-268 (invisibilidade por 15 s) para despistar inimigos durante a fuga.")]
        public bool UseScp268 { get; set; } = true;

        [Description("Bots usam SCP-207 (uma dose, em fugas e trajetos longos) e Anti-SCP-207 (vida baixa). Nunca os dois juntos.")]
        public bool UseScp207 { get; set; } = true;

        [Description("Bots pegam armadura do chão e trocam por uma melhor (Class-D/Cientista no máximo a de combate, por causa da penalidade).")]
        public bool UseArmor { get; set; } = true;

        [Description("Bots jogam o SCP-018 em inimigos (de preferência SCPs) quando não há aliados num raio de 30 m, e recuam depois.")]
        public bool UseScp018 { get; set; } = true;

        [Description("Bots usam o SCP-127 como arma principal (munição se regenera) e pegam do chão.")]
        public bool UseScp127 { get; set; } = true;

        [Description("Bots usam o Particle Disruptor (tiro único de longe, rajada de perto) em SCPs e alvos distantes, e pegam do chão.")]
        public bool UseDisruptor { get; set; } = true;

        [Description("Bots usam o Jailbird (golpe e investida) corpo a corpo e pegam Jailbird do chão.")]
        public bool UseJailbird { get; set; } = true;

        [Description("Bots jogam granadas HE (em grupos ou atrás de cobertura) e flash (em quem está à vista). Nunca perto de aliados.")]
        public bool ThrowGrenades { get; set; } = true;

        [Description("Bots armados algemam inimigos humanos que não estão com arma na mão, em vez de atirar.")]
        public bool CuffUnarmedEnemies { get; set; } = true;

        [Description("Depois de algemar, o bot leva o prisioneiro até a zona de fuga na Surface (o prisioneiro vira do time do bot).")]
        public bool EscortPrisoners { get; set; } = true;

        [Description("Class-D e Cientistas (sem algemas) tentam escapar pela Surface: vão até um portão e depois para a zona de fuga.")]
        public bool TryEscape { get; set; } = true;

        [Description("Itens a menos desta distância (m) ainda são coletados mesmo quando o bot está tentando escapar.")]
        public float EscapeLootDistance { get; set; } = 8f;

        [Description("Quantos segundos antes da descontaminação da LCZ os bots largam o que estão fazendo e saem da zona (e param de entrar nela).")]
        public float LczEvacuateSeconds { get; set; } = 150f;

        [Description("Abaixo destes segundos para a descontaminação, o bot ignora inimigos e só corre para sair da LCZ.")]
        public float LczPanicSeconds { get; set; } = 45f;

        [Description("Bots se curam com medkit/analgésico/SCP-500/adrenalina quando a vida fica abaixo desta fração e não há inimigo à vista.")]
        public float HealBelowFraction { get; set; } = 0.6f;
    }
}
