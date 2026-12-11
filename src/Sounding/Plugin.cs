using BepInEx;

namespace Sounding
{
    [BepInPlugin("dev.sewerlabs.sounding", "Sounding", "0.1.0")]
    public sealed class Plugin : BaseUnityPlugin
    {
        private void Awake()
        {
            Logger.LogInfo("Sounding scaffold loaded.");
        }
    }
}
