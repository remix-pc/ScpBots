using System.Collections.Generic;
using NetworkManagerUtils.Dummies;

namespace ScpBots.Ai
{
    /// <summary>
    /// Aciona as "ações de dummy" do jogo (o framework de emulação de input dos dummies, 14.1+).
    /// A lista vem de DummyActionCollector.ServerGetActions: entradas com Action == null são categorias,
    /// por exemplo "GunE11SR (#123)", seguidas das ações "Shoot->Click", "Reload->Click", "Zoom->Hold"...
    /// As ações de uma arma só aparecem depois que ela fica equipada por um frame.
    /// </summary>
    public static class DummyInput
    {
        public static bool InvokeItemAction(ReferenceHub hub, ushort serial, string actionName)
        {
            if (hub == null || !hub.IsDummy)
                return false;

            List<DummyAction> actions = DummyActionCollector.ServerGetActions(hub);
            string suffix = "(#" + serial + ")";
            bool inCategory = false;
            for (int i = 0; i < actions.Count; i++)
            {
                DummyAction a = actions[i];
                if (a.Action == null)
                {
                    inCategory = a.Name != null && a.Name.EndsWith(suffix);
                    continue;
                }
                if (inCategory && a.Name == actionName)
                {
                    a.Action();
                    return true;
                }
            }
            return false;
        }
    }
}
