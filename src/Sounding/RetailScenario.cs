using System.Threading.Tasks;
using SeaPower;
using SeapowerUI;
using UnityEngine.SceneManagement;

namespace Sounding
{
    internal static class RetailScenario
    {
        // Main thread, at arm and on the slow LateUpdate poll only. An unqualified
        // build must still be able to record, even if game types have changed.
        internal static ScenarioContext Read(Task<MissionBinding>? binding)
        {
            if (binding?.Status != TaskStatus.RanToCompletion || binding.Result.Hash != MissionBinding.QualifiedHash)
                return default;
            return QualifiedContext();
        }

        private static bool Loaded(SceneIndex index) => SceneManager.GetSceneByBuildIndex((int)index).isLoaded;

        private static ScenarioContext QualifiedContext()
        {
            if (Loaded(SceneIndex.Mission))
            {
                if (!SceneCreator.InstanceExists(false)) return default;
                var creator = SceneCreator.Instance;
                if (!creator.IsLoadingDone) return new ScenarioContext(ScenarioKind.Loading);
                bool campaign = creator._isLinearCampaign || Loaded(SceneIndex.DynamicCampaign) || Loaded(SceneIndex.LinearCampaign);
                return new ScenarioContext(campaign ? ScenarioKind.CampaignMission : ScenarioKind.Scenario,
                    creator.CurrentMissionName);
            }
            // On the qualified build the editor can be a live page of the
            // main menu. Its own scene need not be loaded.
            if (Loaded(SceneIndex.ScenarioEditor) || WindowHostManager.InstanceExists(false) &&
                WindowHostManager.Instance.CurrentHost?.AssociatedObject is MissionEditorView { IsLoaded: true })
                return new ScenarioContext(ScenarioKind.MissionEditor);
            if (Loaded(SceneIndex.MainMenu)) return new ScenarioContext(ScenarioKind.MainMenu);
            return default;
        }
    }
}
