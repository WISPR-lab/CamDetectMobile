using System.Collections;
using System.Linq;
using NUnit.Framework;
using TMPro;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using UnityEngine.UI;

namespace CamDetect.MultiRoomPrototype.Tests
{
    public sealed class MultiRoomPrototypeFlowTests
    {
        [UnityTest]
        public IEnumerator WelcomeMethodConnectionAndSpaceCountFollowSevenStageFlow()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();

            Assert.AreEqual(PrototypeScreen.Welcome, controller.State.Screen);
            Assert.AreEqual("Begin setup  >", controller.Footer.PrimaryLabel.text);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Method, controller.State.Screen);
            Assert.AreEqual("Step 1 of 7", controller.Header.StepText.text);

            Screen(PrototypeScreen.Method).Element("nfc").Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(PrototypeActionMethod.NfcTag, controller.State.Method);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Connection, controller.State.Screen);
            Assert.IsFalse(FooterPrimary().interactable);

            yield return Click("RunConnectionTestButton");
            Assert.IsTrue(FooterPrimary().interactable);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.SpaceCount, controller.State.Screen);
            Assert.AreEqual("Step 3 of 7", controller.Header.StepText.text);
            Assert.IsTrue(controller.State.Areas.All(space => !space.IsRegistered));
        }

        [UnityTest]
        public IEnumerator MethodPreviewTracksEverySelectedMethod()
        {
            yield return LoadPrototype();
            yield return ClickFooterPrimary();
            MultiRoomPrototypeScreenView method = Screen(PrototypeScreen.Method);

            foreach ((string id, string title, string before, string after) expected in new[]
                     {
                         ("ar", "AR + Button", "Start Action", "Action Finished"),
                         ("qr", "QR Code", "assigned space code", "same space code"),
                         ("nfc", "NFC Tag", "assigned space tag", "same space tag")
                     })
            {
                method.Element(expected.id).Button.onClick.Invoke();
                yield return null;
                Assert.AreEqual(expected.title, method.Element("methodPreviewTitle").Text.text);
                StringAssert.Contains(expected.before, method.Element("methodPreviewStep1").Text.text);
                StringAssert.Contains(expected.after, method.Element("methodPreviewStep2").Text.text);
            }
        }

        [UnityTest]
        public IEnumerator GeneratedPreviewUsesSixChipCapAndRemainder()
        {
            yield return LoadPrototype();
            yield return ReachSpaceCount();
            TMP_InputField input = Screen(PrototypeScreen.SpaceCount).Element("countInput").Input;

            foreach ((int count, int chips, string remainder) expected in new[]
                     {
                         (5, 5, string.Empty),
                         (6, 6, string.Empty),
                         (7, 6, "+ 1 more"),
                         (20, 6, "+ 14 more")
                     })
            {
                SetInput(input, expected.count.ToString());
                yield return null;
                MultiRoomSpaceChipPreview preview = ChipPreview();
                int activeChips = preview.NumberedChipLabels.Count(label =>
                    label.transform.parent.gameObject.activeSelf);
                Assert.AreEqual(expected.chips, activeChips, $"count={expected.count}");
                Assert.AreEqual(!string.IsNullOrEmpty(expected.remainder),
                    preview.MoreChipLabel.transform.parent.gameObject.activeSelf, $"count={expected.count}");
                if (!string.IsNullOrEmpty(expected.remainder))
                    Assert.AreEqual(expected.remainder, preview.MoreChipLabel.text);
            }

            SetInput(input, "0");
            yield return null;
            Assert.IsTrue(ChipPreview().EmptyState.activeSelf);
        }

        [UnityTest]
        public IEnumerator CountThreeRegistrationRenameAddAndDynamicRoiFollowAcceptancePath()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();

            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "3");
            yield return null;
            MultiRoomSpaceChipPreview preview = ChipPreview();
            Assert.AreEqual("space1", preview.NumberedChipLabels[0].text);
            Assert.AreEqual("space3", preview.NumberedChipLabels[2].text);
            Assert.IsTrue(preview.NumberedChipLabels[2].transform.parent.gameObject.activeSelf);
            Assert.IsFalse(preview.NumberedChipLabels[3].transform.parent.gameObject.activeSelf);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Registration, controller.State.Screen);
            Assert.AreEqual(3, controller.State.Areas.Count);

            yield return RegisterAndSave();
            TMP_InputField nameInput = Screen(PrototypeScreen.Registration).Element("spaceInput").Input;
            SetInput(nameInput, "Living Area");
            yield return null;
            yield return RegisterAndSave();
            yield return RegisterAndSave();

            Assert.AreEqual(PrototypeScreen.AreaReview, controller.State.Screen);
            string review = Screen(PrototypeScreen.AreaReview).Element("detail").Text.text;
            StringAssert.Contains("space1", review);
            StringAssert.Contains("Living Area", review);
            StringAssert.Contains("space3", review);

            yield return Click("AddAnotherSpaceButton");
            Assert.AreEqual("space4", controller.State.CurrentArea.Name);
            Assert.IsFalse(controller.State.CurrentArea.IsRegistered);
            yield return RegisterAndSave();
            Assert.AreEqual(4, controller.State.Areas.Count);

            yield return ClickFooterPrimary(); // review -> connection pairs
            Assert.AreEqual(PrototypeScreen.Connections, controller.State.Screen);
            string firstPair = Screen(PrototypeScreen.Connections).Element("pair").Text.text;
            StringAssert.Contains("space1", firstPair);
            StringAssert.Contains("Living Area", firstPair);
            yield return ClickFooterPrimary(); // review graph
            StringAssert.Contains("space4", Screen(PrototypeScreen.Connections).Element("detail").Text.text);
            yield return ClickFooterPrimary(); // ROI

            Assert.AreEqual(PrototypeScreen.RoiSelection, controller.State.Screen);
            Assert.AreEqual(4, controller.DynamicRoiRows.Count);
            CollectionAssert.AreEqual(
                controller.State.Areas.Select(space => space.Id),
                controller.DynamicRoiRows.Select(row => row.SpaceId));
            Assert.AreEqual("Living Area", controller.DynamicRoiRows[1].NameLabel.text);

            controller.DynamicRoiRows[0].ToggleButton.onClick.Invoke();
            yield return null;
            Assert.IsTrue(controller.State.Areas[0].IsRoi);
            Assert.IsTrue(FooterPrimary().interactable);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Groups, controller.State.Screen);
            StringAssert.Contains("space1", Screen(PrototypeScreen.Groups).Element("detail").Text.text);
            yield return ClickFooterPrimary(); // readiness
            StringAssert.Contains("Living Area", Screen(PrototypeScreen.Readiness).Element("detail").Text.text);
            yield return ClickFooterPrimary(); // baseline
            LayoutElement liveHeaderLayout = controller.Header.StepText.GetComponent<LayoutElement>();
            Assert.AreEqual(280f, liveHeaderLayout.preferredWidth);
            controller.Header.StepText.ForceMeshUpdate();
            Assert.LessOrEqual(controller.Header.StepText.preferredHeight,
                controller.Header.StepText.rectTransform.rect.height + 0.1f,
                "Live round/action summary should fit without ellipsis.");
            yield return ClickFooterPrimary(); // action ready
            StringAssert.Contains("space1", Screen(PrototypeScreen.ActionReady).Element("instruction").Text.text);
            yield return ClickFooterSecondary(); // wrong-tag candidate must use another registered space
            StringAssert.Contains("Living Area", controller.ModalTitle.text);
            yield return ClickModalPrimary();

            controller.State.StopSession();
            controller.Coordinator.RefreshPresentation();
            yield return null;
            StringAssert.Contains("Living Area", Screen(PrototypeScreen.Complete).Element("detail").Text.text);
        }

        [UnityTest]
        public IEnumerator DynamicRoiRowsMatchCountsOneTwoFiveEightAndTwenty()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();

            foreach (int count in new[] { 1, 2, 5, 8, 20 })
            {
                controller.State.ConfigureSpaces(count);
                controller.State.Screen = PrototypeScreen.RoiSelection;
                controller.Coordinator.RefreshPresentation();
                yield return null;

                Assert.AreEqual(count, controller.DynamicRoiRows.Count, $"count={count}");
                CollectionAssert.AreEqual(
                    controller.State.Areas.Select(space => space.Id),
                    controller.DynamicRoiRows.Select(row => row.SpaceId),
                    $"count={count}");
                Assert.IsTrue(controller.State.ConnectionsReferenceExistingSpaces(), $"count={count}");

                if (count == 20)
                {
                    MultiRoomPrototypeScreenView roi = Screen(PrototypeScreen.RoiSelection);
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(roi.Content);
                    Assert.Greater(LayoutUtility.GetPreferredHeight(roi.Content), roi.ScrollRect.viewport.rect.height,
                        "Twenty spaces must create vertically scrollable content.");
                    Assert.AreSame(roi.Element("spaceList").Target.transform,
                        controller.DynamicRoiRows[19].transform.parent);
                }
            }
        }

        [UnityTest]
        public IEnumerator LongDynamicSpaceNameWrapsWithoutOverlappingRowStatus()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            controller.State.ConfigureSpaces(2);
            controller.State.Areas[0].Name = "Large Combined Living and Dining Area";
            controller.State.Screen = PrototypeScreen.RoiSelection;
            controller.Coordinator.RefreshPresentation();
            yield return null;
            Canvas.ForceUpdateCanvases();

            MultiRoomPrototypeSpaceRowView row = controller.DynamicRoiRows[0];
            Assert.AreEqual("Large Combined Living and Dining Area", row.NameLabel.text);
            Assert.GreaterOrEqual(row.NameLabel.rectTransform.rect.height, 60f);
            Vector3[] nameCorners = new Vector3[4];
            Vector3[] stateCorners = new Vector3[4];
            row.NameLabel.rectTransform.GetWorldCorners(nameCorners);
            row.StateLabel.rectTransform.GetWorldCorners(stateCorners);
            Assert.LessOrEqual(nameCorners[2].x, stateCorners[0].x + 0.01f);
        }

        [UnityTest]
        public IEnumerator InvalidCountDisablesContinueAndDirectInputUsesConfiguredLimit()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            TMP_InputField input = Screen(PrototypeScreen.SpaceCount).Element("countInput").Input;

            SetInput(input, "0");
            yield return null;
            Assert.IsFalse(FooterPrimary().interactable);
            SetInput(input, (controller.MaxSpaceCount + 1).ToString());
            yield return null;
            Assert.IsFalse(FooterPrimary().interactable);
            SetInput(input, "8");
            yield return null;
            Assert.IsTrue(FooterPrimary().interactable);
            Assert.IsTrue(ChipPreview().MoreChipLabel.transform.parent.gameObject.activeSelf);
            Assert.AreEqual("+ 2 more", ChipPreview().MoreChipLabel.text);
        }

        [UnityTest]
        public IEnumerator SelectingMethodPreservesMethodScrollPosition()
        {
            yield return LoadPrototype();
            yield return ClickFooterPrimary();
            MultiRoomPrototypeScreenView method = Screen(PrototypeScreen.Method);
            MakeOverflowing(method);
            method.ScrollRect.verticalNormalizedPosition = 0.37f;
            method.Element("qr").Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(0.37f, method.ScrollRect.verticalNormalizedPosition, 0.02f);
        }

        [UnityTest]
        public IEnumerator IncrementingSpaceCountPreservesSpaceCountScrollPosition()
        {
            yield return LoadPrototype();
            yield return ReachSpaceCount();
            MultiRoomPrototypeScreenView count = Screen(PrototypeScreen.SpaceCount);
            MakeOverflowing(count);
            count.ScrollRect.verticalNormalizedPosition = 0.37f;
            count.Element("plus").Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(0.37f, count.ScrollRect.verticalNormalizedPosition, 0.02f);
            count.ScrollRect.verticalNormalizedPosition = 0.43f;
            count.Element("minus").Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual(0.43f, count.ScrollRect.verticalNormalizedPosition, 0.02f);
        }

        [UnityTest]
        public IEnumerator RegisteringSpacePreservesRegistrationScrollPosition()
        {
            yield return LoadPrototype();
            yield return ReachSpaceCount();
            yield return ClickFooterPrimary();
            MultiRoomPrototypeScreenView registration = Screen(PrototypeScreen.Registration);
            MakeOverflowing(registration);
            registration.ScrollRect.verticalNormalizedPosition = 0.37f;
            yield return ClickFooterSecondary();
            Assert.AreEqual(0.37f, registration.ScrollRect.verticalNormalizedPosition, 0.02f);
        }

        [UnityTest]
        public IEnumerator NavigatingToDifferentScreenResetsDestinationToTop()
        {
            yield return LoadPrototype();
            yield return ClickFooterPrimary();
            MultiRoomPrototypeScreenView connection = Screen(PrototypeScreen.Connection);
            MakeOverflowing(connection);
            connection.ScrollRect.verticalNormalizedPosition = 0.19f;
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Connection, Controller().State.Screen);
            Assert.AreEqual(1f, connection.ScrollRect.verticalNormalizedPosition, 0.001f);
        }

        [UnityTest]
        public IEnumerator CountChangeConfirmationCancelPreservesAndConfirmResets()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            yield return ClickFooterPrimary(); // default five -> registration
            yield return ClickFooterSecondary(); // register first
            string originalTag = controller.State.CurrentArea.TagId;
            yield return Click("BackButton"); // registration index zero -> count
            Assert.AreEqual(PrototypeScreen.SpaceCount, controller.State.Screen);

            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "2");
            yield return null;
            yield return ClickFooterPrimary();
            Assert.IsTrue(controller.ModalLayer.activeSelf);
            StringAssert.Contains("tag registrations", controller.ModalBody.text);

            yield return ClickModalSecondary();
            Assert.AreEqual(5, controller.State.Areas.Count);
            Assert.AreEqual(originalTag, controller.State.Areas[0].TagId);
            Assert.IsFalse(controller.ModalLayer.activeSelf);

            yield return ClickFooterPrimary();
            yield return ClickModalPrimary();
            Assert.AreEqual(PrototypeScreen.Registration, controller.State.Screen);
            Assert.AreEqual(2, controller.State.Areas.Count);
            Assert.IsTrue(controller.State.Areas.All(space => !space.IsRegistered && string.IsNullOrEmpty(space.TagId)));
            Assert.IsTrue(controller.State.ConnectionsReferenceExistingSpaces());
        }

        [UnityTest]
        public IEnumerator RegistrationHasOneFooterActionAndTraversesAllConfiguredSpaces()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "2");
            yield return null;
            yield return ClickFooterPrimary();

            Assert.IsFalse(FooterPrimary().interactable);
            Assert.IsTrue(FooterSecondary().gameObject.activeSelf);
            Assert.AreEqual("Ready to register", Screen(PrototypeScreen.Registration).Element("detail").Text.text);
            Assert.AreEqual("No tag assigned", Screen(PrototypeScreen.Registration).Element("registrationIdentifier").Text.text);
            Assert.AreEqual("WAITING FOR MOCK TAG", Screen(PrototypeScreen.Registration).Element("registrationBadge").Text.text);
            Assert.AreEqual(0, Screen(PrototypeScreen.Registration).GetComponentsInChildren<Button>(true)
                .Count(button => button.GetComponentInChildren<TMP_Text>(true)?.text.Contains("Register") == true));

            yield return ClickFooterSecondary();
            Assert.IsTrue(FooterPrimary().interactable);
            Assert.AreEqual("Space registered", Screen(PrototypeScreen.Registration).Element("detail").Text.text);
            Assert.AreEqual("REGISTERED", Screen(PrototypeScreen.Registration).Element("registrationBadge").Text.text);
            Assert.AreEqual(controller.State.CurrentArea.TagId,
                Screen(PrototypeScreen.Registration).Element("registrationIdentifier").Text.text);
            string tag = controller.State.CurrentArea.TagId;
            SetInput(Screen(PrototypeScreen.Registration).Element("spaceInput").Input, "Renamed after tag");
            yield return null;
            Assert.AreEqual(tag, controller.State.CurrentArea.TagId);
            Assert.IsTrue(controller.State.CurrentArea.IsRegistered);
            yield return ClickFooterPrimary();
            Assert.AreEqual(1, controller.State.RegistrationIndex);
            Assert.IsFalse(FooterPrimary().interactable);
            yield return RegisterAndSave();
            Assert.AreEqual(PrototypeScreen.AreaReview, controller.State.Screen);
        }

        [UnityTest]
        public IEnumerator WrongTagIsDisabledWithoutAnotherRegisteredSpace()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            controller.State.ConfigureSpaces(1);
            controller.State.Areas[0].IsRegistered = true;
            controller.State.Areas[0].TagId = "only-tag";
            controller.State.Areas[0].IsRoi = true;
            Assert.IsTrue(controller.State.TryBuildGroups(out _));
            controller.State.Screen = PrototypeScreen.ActionReady;
            controller.Coordinator.RefreshPresentation();
            yield return null;

            Assert.IsTrue(FooterSecondary().gameObject.activeSelf);
            Assert.IsFalse(FooterSecondary().interactable);
            Assert.IsTrue(Screen(PrototypeScreen.ActionReady).Element("wrongTagHint").Target.activeSelf);
        }

        [UnityTest]
        public IEnumerator DisablingReadyProductionCoordinatorInvalidatesContinueInPlayMode()
        {
            yield return LoadPrototype();
            var root = new GameObject("ProductionCoordinatorLifecycleProbe");
            root.SetActive(false);
            MultiRoomStudyCoordinator coordinator = root.AddComponent<MultiRoomStudyCoordinator>();
            coordinator.ConfigureForTests(
                MultiRoomRuntimeMode.Production,
                new MultiRoomMockConnectionService());
            root.SetActive(true);
            coordinator.NavigateTo(PrototypeScreen.Connection);

            Assert.IsTrue(coordinator.TryRunConnectionPreflight());
            Assert.IsTrue(coordinator.CanContinueFromConnection);

            coordinator.enabled = false;
            yield return null;

            Assert.AreEqual(MultiRoomPreflightState.ConnectionLost, coordinator.LatestPreflight.State);
            Assert.IsFalse(coordinator.CanContinueFromConnection);
            Assert.IsFalse(coordinator.State.ConnectionChecked);

            Object.Destroy(root);
            yield return null;
        }

        private static IEnumerator ReachSpaceCount()
        {
            yield return ClickFooterPrimary(); // welcome -> method
            yield return ClickFooterPrimary(); // method -> connection
            yield return Click("RunConnectionTestButton");
            yield return ClickFooterPrimary(); // connection -> count
        }

        private static IEnumerator RegisterAndSave()
        {
            Assert.IsFalse(FooterPrimary().interactable);
            yield return ClickFooterSecondary();
            Assert.IsTrue(FooterPrimary().interactable);
            yield return ClickFooterPrimary();
        }

        private static IEnumerator LoadPrototype()
        {
#if UNITY_EDITOR
            // Mock scene tests load the asset explicitly; production build settings
            // intentionally enable only the study scene.
            yield return UnityEditor.SceneManagement.EditorSceneManager.LoadSceneAsyncInPlayMode(
                "Assets/Scenes/MultiRoomPrototype.unity", new LoadSceneParameters(LoadSceneMode.Single));
#else
            yield return SceneManager.LoadSceneAsync("MultiRoomPrototype", LoadSceneMode.Single);
#endif
            yield return null;
            yield return null;
            Assert.IsNotNull(Controller());
        }

        private static MultiRoomPrototypeController Controller()
        {
            return Object.FindObjectOfType<MultiRoomPrototypeController>();
        }

        private static MultiRoomPrototypeScreenView Screen(PrototypeScreen screen)
        {
            return Controller().Screens.Single(view => view.Screen == screen);
        }

        private static MultiRoomSpaceChipPreview ChipPreview()
        {
            return Screen(PrototypeScreen.SpaceCount).Element("preview").Target
                .GetComponent<MultiRoomSpaceChipPreview>();
        }

        private static void MakeOverflowing(MultiRoomPrototypeScreenView view)
        {
            ContentSizeFitter fitter = view.Content.GetComponent<ContentSizeFitter>();
            if (fitter != null)
                fitter.enabled = false;
            Vector2 size = view.Content.sizeDelta;
            size.y = view.ScrollRect.viewport.rect.height + 600f;
            view.Content.sizeDelta = size;
            Canvas.ForceUpdateCanvases();
        }

        private static void SetInput(TMP_InputField input, string value)
        {
            input.text = value;
        }

        private static IEnumerator ClickFooterPrimary()
        {
            FooterPrimary().onClick.Invoke();
            yield return null;
        }

        private static IEnumerator ClickFooterSecondary()
        {
            FooterSecondary().onClick.Invoke();
            yield return null;
        }

        private static IEnumerator ClickModalPrimary()
        {
            Controller().ModalPrimaryButton.onClick.Invoke();
            yield return null;
        }

        private static IEnumerator ClickModalSecondary()
        {
            Controller().ModalSecondaryButton.onClick.Invoke();
            yield return null;
        }

        private static IEnumerator Click(string name)
        {
            GameObject target = GameObject.Find(name);
            Assert.IsNotNull(target, name);
            Button button = target.GetComponent<Button>();
            Assert.IsNotNull(button, name);
            button.onClick.Invoke();
            yield return null;
        }

        private static Button FooterPrimary()
        {
            return Controller().Footer.PrimaryButton;
        }

        private static Button FooterSecondary()
        {
            return Controller().Footer.SecondaryButton;
        }
    }
}
