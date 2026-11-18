using System;
using System.Linq;
using UnityEngine;

namespace CamDetect.MultiRoomPrototype
{
    internal sealed partial class MultiRoomFlowPresentation
    {
        private AdaptiveStudyRound[] graphRounds = Array.Empty<AdaptiveStudyRound>();
        private string graphPlanKey, graphSetupLimitation;
        private int graphPreviewPosition;
        private PrototypeScreen? graphPlacement;
        private bool illustrativeGraphsHidden;
        private MultiRoomSpaceGraphView Graph => presenter.SpaceGraph;
        private void WireGraphControls()
        {
            if (Graph == null) return;
            SetButtonAction(Graph.ToggleButton, ToggleSpaceGraph);
            SetButtonAction(Graph.PreviousRoundButton, () => ChangeGraphPreview(-1));
            SetButtonAction(Graph.NextRoundButton, () => ChangeGraphPreview(1));
            SetButtonAction(Graph.ZoomInButton, () => Graph.ChangeZoom(1.2f));
            SetButtonAction(Graph.ZoomOutButton, () => Graph.ChangeZoom(1 / 1.2f));
            SetButtonAction(Graph.FitButton, Graph.FitWidth);
        }
        private void ToggleSpaceGraph() { Graph?.ToggleExpanded(); BindCurrentScreen(); }
        private void ShowSpaceGraph()
        { Graph?.SetExpanded(true); resetScrollToTopRequested = true; BindCurrentScreen(); }
        private void ChangeGraphPreview(int delta)
        { graphPreviewPosition = Mathf.Clamp(graphPreviewPosition + delta, 0, Math.Max(0, graphRounds.Length - 1)); BindCurrentScreen(); }
        private void RefreshGraphPlan()
        {
            string key = string.Join("|", state.Areas.Select(a => a.Id + ":" + a.Name + ":" + a.IsRoi + ":" + a.IsTransit)) +
                "/" + state.WholeHome + "/" + string.Join("|", state.Connections.Select(c => c.FromId + ":" + c.ToId + ":" + c.DoorOrOpenBoundary + c.RequiredPassThrough + c.VisibleFromEachOther));
            if (key == graphPlanKey) return;
            graphPlanKey = key; graphPreviewPosition = 0; graphSetupLimitation = null; graphRounds = Array.Empty<AdaptiveStudyRound>();
            try
            {
                if (!state.TryBuildGroups(out string error)) throw new InvalidOperationException(error);
                graphRounds = MultiRoomAdaptiveStudyScheduler.BuildRounds(state);
            }
            catch (Exception exception)
            {
                graphSetupLimitation = exception.Message.StartsWith("NO_REPRESENTED_SAFE_AREA", StringComparison.Ordinal)
                    ? "Setup limitation: this round has no configured safe area outside its targets. Review the spaces and target selection."
                    : exception.Message.StartsWith("NO_SAFE_AREA_ACCESS", StringComparison.Ordinal)
                    ? "Setup limitation: a target has no configured doorway access from this round's safe area without crossing another current-round ROI. Review connections."
                    : "Setup limitation: " + exception.Message;
            }
        }
        private void BindSpaceGraph()
        {
            if (Graph == null) return;
            if (coordinator.ShowingInterruptedExperiment)
            { Graph.gameObject.SetActive(false); graphPlacement = null; return; }
            // Also covers actual-scene tests switching the stage after serialized startup.
            if (coordinator.IsNfcAnalyzedStudy && !illustrativeGraphsHidden)
            {
                foreach (var screen in screens)
                    foreach (var item in screen.GetComponentsInChildren<Transform>(true))
                        if (item.name == "AreaGraph") item.gameObject.SetActive(false);
                illustrativeGraphsHidden = true;
            }
            bool live = coordinator.CaptureSession?.IsActive == true && coordinator.AdaptiveStudy != null;
            bool review = state.Screen == PrototypeScreen.Connections && state.GraphReviewVisible;
            bool preview = !live && (state.Screen == PrototypeScreen.Groups || state.Screen == PrototypeScreen.Readiness) &&
                (coordinator.CaptureSession == null || coordinator.CaptureSession.Phase == CapturePhase.Idle || coordinator.CaptureSession.Phase == CapturePhase.Failed);
            // Redesign v2: before the session, Rounds and Ready to start use their own maps; the graph is only shown live.
            if (coordinator.IsNfcAnalyzedStudy && preview)
            {
                RefreshGraphPlan();
                if (graphSetupLimitation != null)
                {
                    SetText(state.Screen, "body", graphSetupLimitation);
                    if (state.Screen == PrototypeScreen.Readiness) Primary("Review study setup", () => Navigate(PrototypeScreen.Connections));
                }
            }
            // The live graph keeps its existing behaviour (tests rely on its focus during actions); on the
            // waiting screen it now sits below the redesigned waiting content.
            bool shown = coordinator.IsNfcAnalyzedStudy && (review || live &&
                (state.Screen == PrototypeScreen.Readiness || state.Screen == PrototypeScreen.ActionReady || state.Screen == PrototypeScreen.ActionActive));
            Graph.gameObject.SetActive(shown);
            if (!shown) { graphPlacement = null; return; }
            if (Graph.transform.parent != screenLookup[state.Screen].Content)
                Graph.transform.SetParent(screenLookup[state.Screen].Content, false);
            if (graphPlacement != state.Screen)
            {
                Graph.transform.SetSiblingIndex(state.Screen == PrototypeScreen.Readiness ? 1 : 3);
                Graph.SetExpanded(review || preview || state.Screen == PrototypeScreen.Readiness);
                graphPlacement = state.Screen;
            }
            AdaptiveStudyRound round = null;
            if (preview) { RefreshGraphPlan(); round = graphRounds.ElementAtOrDefault(graphPreviewPosition); }
            if (live) round = coordinator.AdaptiveStudy.CurrentRound;
            var model = MultiRoomSpaceGraphModel.Build(state, round, live ? coordinator.AdaptiveStudy.ActiveSpaceId : null);
            Graph.Bind(model, round?.RoundId ?? 0, live ? state.RoundCount : graphRounds.Length,
                preview && graphRounds.Length > 1, live && round.RoundId > 1 && coordinator.AdaptiveStudy.State == AdaptiveStudyState.Cooldown);
            if (preview && graphSetupLimitation != null)
            {
                SetText(state.Screen, "body", graphSetupLimitation);
                if (state.Screen == PrototypeScreen.Readiness) Primary("Review study setup", () => Navigate(PrototypeScreen.Connections));
            }
        }
    }
}
