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
            Assert.AreEqual(PrototypeScreen.MapGuide, controller.State.Screen);
            Assert.AreEqual("Step 3 of 7", controller.Header.StepText.text);
            Assert.AreEqual("List my spaces", controller.Footer.PrimaryLabel.text);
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
        public IEnumerator SpaceCountShowsOneNameFieldPerSpaceAndContinueNeedsEveryName()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            MultiRoomPrototypeScreenView count = Screen(PrototypeScreen.SpaceCount);
            TMP_InputField input = count.Element("countInput").Input;

            SetInput(input, "3");
            yield return null;
            Assert.IsTrue(count.Element("spaceRow3").Target.activeSelf);
            Assert.IsFalse(count.Element("spaceRow4").Target.activeSelf);
            Assert.AreEqual("Name space 3, e.g. Study", ((TMP_Text)count.Element("spaceName3").Input.placeholder).text);
            Assert.IsFalse(FooterPrimary().interactable, "Continue stays off until every space has a name.");

            yield return FillNames(3, "Bedroom", "Hallway");
            Assert.IsFalse(FooterPrimary().interactable);
            yield return FillNames(3, "Bedroom", "Hallway", "Kitchen");
            Assert.IsTrue(FooterPrimary().interactable);

            count.Element("plus").Button.onClick.Invoke();
            yield return null;
            Assert.IsTrue(count.Element("spaceRow4").Target.activeSelf);
            Assert.IsFalse(FooterPrimary().interactable, "A new empty field needs a name too.");
            count.Element("minus").Button.onClick.Invoke();
            yield return null;
            Assert.IsTrue(FooterPrimary().interactable);

            SetInput(input, controller.MaxSpaceCount.ToString());
            yield return null;
            Assert.IsTrue(count.Element($"spaceRow{controller.MaxSpaceCount}").Target.activeSelf);
            Assert.AreEqual("Bedroom", count.Element("spaceName1").Input.text, "Typed names stay when the count grows.");
        }

        [UnityTest]
        public IEnumerator CountThreeNamesConnectionsRegistrationRoiAndRoundsFollowAcceptancePath()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();

            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "3");
            yield return null;
            yield return FillNames(3, "Bedroom", "Living Area", "Kitchen");
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Connections, controller.State.Screen);
            Assert.AreEqual("Step 4 of 7", controller.Header.StepText.text);
            Assert.AreEqual("Done", controller.Footer.PrimaryLabel.text);
            CollectionAssert.AreEqual(new[] { "Bedroom", "Living Area", "Kitchen" }, controller.State.Areas.Select(area => area.Name));

            MultiRoomPrototypeScreenView connections = Screen(PrototypeScreen.Connections);
            Assert.AreEqual("Not connected yet", connections.Element("linkSummary1").Text.text);
            connections.Element("linkChip2").Button.onClick.Invoke(); // Bedroom row is open by default.
            yield return null;
            Assert.AreEqual("Living Area", connections.Element("linkSummary1").Text.text);
            Assert.AreEqual("Bedroom", connections.Element("linkSummary2").Text.text);
            Assert.IsFalse(FooterPrimary().interactable, "Kitchen has no connection yet, so Done stays off.");
            controller.State.SetLinked("space_02", "space_03", true);
            controller.Coordinator.RefreshPresentation();
            yield return null;
            Assert.IsTrue(FooterPrimary().interactable);

            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Registration, controller.State.Screen);
            Assert.AreEqual("Step 5 of 7", controller.Header.StepText.text);
            yield return RegisterAndSave();
            yield return RegisterAndSave();
            yield return RegisterAndSave();

            Assert.AreEqual(PrototypeScreen.AreaReview, controller.State.Screen);
            Assert.AreEqual("3 spaces mapped", Screen(PrototypeScreen.AreaReview).Element("title").Text.text);
            string review = Screen(PrototypeScreen.AreaReview).Element("detail").Text.text;
            StringAssert.Contains("Bedroom", review);
            StringAssert.Contains("Living Area", review);
            StringAssert.Contains("Kitchen", review);

            yield return Click("AddAnotherSpaceButton");
            Assert.AreEqual("space4", controller.State.CurrentArea.Name);
            Assert.IsFalse(controller.State.CurrentArea.IsRegistered);
            yield return RegisterAndSave();
            Assert.AreEqual(4, controller.State.Areas.Count);
            Assert.IsTrue(Screen(PrototypeScreen.AreaReview).Element("reviewRow4").Target.activeSelf);

            yield return ClickFooterPrimary(); // review -> regions of interest
            Assert.AreEqual(PrototypeScreen.RoiSelection, controller.State.Screen);
            Assert.AreEqual("Step 6 of 7", controller.Header.StepText.text);
            MultiRoomPrototypeScreenView roi = Screen(PrototypeScreen.RoiSelection);
            Assert.IsTrue(roi.Element("roiNode4").Target.activeSelf);
            Assert.IsFalse(roi.Element("roiNode5").Target.activeSelf);
            Assert.AreEqual("Living Area", roi.Element("roiNode2").Text.text);
            Assert.IsFalse(FooterPrimary().interactable);

            roi.Element("roiNode1").Button.onClick.Invoke();
            yield return null;
            Assert.IsTrue(controller.State.Areas[0].IsRoi);
            Assert.AreEqual("Continue with 1 space", controller.Footer.PrimaryLabel.text);
            Assert.IsTrue(FooterPrimary().interactable);
            yield return ClickFooterPrimary();
            Assert.AreEqual(PrototypeScreen.Groups, controller.State.Screen);
            Assert.AreEqual("1 round created", Screen(PrototypeScreen.Groups).Element("title").Text.text);
            StringAssert.Contains("Bedroom", Screen(PrototypeScreen.Groups).Element("detail").Text.text);
            yield return ClickFooterPrimary(); // readiness
            Assert.AreEqual("Setup complete", controller.Header.StepText.text);
            Assert.AreEqual("Bedroom", Screen(PrototypeScreen.Readiness).Element("readyTargets").Text.text);
            StringAssert.Contains("Living Area", Screen(PrototypeScreen.Readiness).Element("detail").Text.text);
            yield return ClickFooterPrimary(); // baseline
            LayoutElement liveHeaderLayout = controller.Header.StepText.GetComponent<LayoutElement>();
            Assert.AreEqual(280f, liveHeaderLayout.preferredWidth);
            controller.Header.StepText.ForceMeshUpdate();
            Assert.LessOrEqual(controller.Header.StepText.preferredHeight,
                controller.Header.StepText.rectTransform.rect.height + 0.1f,
                "Live round/action summary should fit without ellipsis.");
            yield return ClickFooterPrimary(); // action ready
            StringAssert.Contains("Bedroom", Screen(PrototypeScreen.ActionReady).Element("instruction").Text.text);
            yield return ClickFooterSecondary(); // wrong-tag candidate must use another registered space
            StringAssert.Contains("Living Area", controller.ModalTitle.text);
            yield return ClickModalPrimary();

            controller.State.StopSession();
            controller.Coordinator.RefreshPresentation();
            yield return null;
            StringAssert.Contains("Living Area", Screen(PrototypeScreen.Complete).Element("detail").Text.text);
        }

        [UnityTest]
        public IEnumerator ConnectionsAreTwoWayAndUnpickedPairsStayDisconnected()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "3");
            yield return null;
            yield return FillNames(3, "Bedroom", "Hallway", "Kitchen");
            yield return ClickFooterPrimary();
            MultiRoomPrototypeScreenView connections = Screen(PrototypeScreen.Connections);

            connections.Element("linkChip2").Button.onClick.Invoke(); // Bedroom -> Hallway
            yield return null;
            connections.Element("linkRow2").Button.onClick.Invoke(); // open Hallway
            yield return null;
            Assert.IsTrue(connections.Element("linkChip1").SelectedIndicator.activeSelf,
                "Bedroom shows as picked under Hallway.");
            Assert.IsFalse(connections.Element("linkChip2").Target.activeSelf, "A space never lists itself.");
            connections.Element("linkChip3").Button.onClick.Invoke(); // Hallway -> Kitchen
            yield return null;

            MultiRoomPrototypeState state = controller.State;
            Assert.IsTrue(state.AreLinked("space_01", "space_02"));
            Assert.IsTrue(state.AreLinked("space_02", "space_01"));
            Assert.IsTrue(state.AreLinked("space_02", "space_03"));
            Assert.IsFalse(state.AreLinked("space_01", "space_03"), "Unpicked pairs are not connected.");
            Assert.AreEqual(1, state.Connections.Count(connection => !connection.IsConnected));
            Assert.IsTrue(state.Connections.All(connection => !connection.RequiredPassThrough && !connection.VisibleFromEachOther),
                "The connections screen only sets door or open boundary links.");

            connections.Element("linkChip1").Button.onClick.Invoke(); // unpick Bedroom under Hallway
            yield return null;
            Assert.IsFalse(state.AreLinked("space_01", "space_02"));
            Assert.AreEqual("Not connected yet", connections.Element("linkSummary1").Text.text);
        }

        [UnityTest]
        public IEnumerator DynamicRoiRowsAndMapNodesMatchCountsOneTwoFiveEightAndTwenty()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            MultiRoomPrototypeScreenView roi = Screen(PrototypeScreen.RoiSelection);

            foreach (int count in new[] { 1, 2, 5, 8, 20 })
            {
                controller.State.ConfigureSpaces(count);
                controller.State.Screen = PrototypeScreen.RoiSelection;
                controller.Coordinator.RefreshPresentation();
                yield return null;

                for (int index = 1; index <= 20; index++)
                {
                    Assert.AreEqual(index <= count, roi.Element($"roiRow{index}").Target.activeSelf, $"count={count} row={index}");
                    Assert.AreEqual(index <= count, roi.Element($"roiNode{index}").Target.activeSelf, $"count={count} node={index}");
                }
                Assert.IsTrue(controller.State.ConnectionsReferenceExistingSpaces(), $"count={count}");

                if (count == 20)
                {
                    Canvas.ForceUpdateCanvases();
                    LayoutRebuilder.ForceRebuildLayoutImmediate(roi.Content);
                    Assert.Greater(LayoutUtility.GetPreferredHeight(roi.Content), roi.ScrollRect.viewport.rect.height,
                        "Twenty spaces must create vertically scrollable content.");
                }
            }
        }

        [UnityTest]
        public IEnumerator MapPlacesConnectedSpacesInRowsWithoutOverlap()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            MultiRoomPrototypeState state = controller.State;
            state.ConfigureSpaces(8);
            for (int index = 1; index < 8; index++)
                state.SetLinked("space_01", $"space_{index + 1:00}", true); // seven spaces one step from space 1
            state.Screen = PrototypeScreen.RoiSelection;
            controller.Coordinator.RefreshPresentation();
            yield return null;
            yield return null;

            MultiRoomPrototypeScreenView roi = Screen(PrototypeScreen.RoiSelection);
            MultiRoomV2SpaceMap map = roi.Element("roiMap").Target.GetComponent<MultiRoomV2SpaceMap>();
            Assert.AreEqual(7, map.LinkCount);
            Assert.AreEqual(4, map.RowCount, "Space 1 on top, then seven neighbours wrapped three to a row.");
            RectTransform first = (RectTransform)roi.Element("roiNode1").Target.transform;
            var boxes = Enumerable.Range(1, 8)
                .Select(index => (RectTransform)roi.Element($"roiNode{index}").Target.transform)
                .Select(rect => new Rect(rect.anchoredPosition - rect.sizeDelta * 0.5f, rect.sizeDelta))
                .ToList();
            for (int a = 0; a < boxes.Count; a++)
                for (int b = a + 1; b < boxes.Count; b++)
                    Assert.IsFalse(boxes[a].Overlaps(boxes[b]), $"node {a + 1} overlaps node {b + 1}");
            Assert.IsTrue(boxes.Skip(1).All(box => box.center.y < first.anchoredPosition.y), "Neighbours sit below space 1.");
        }

        [UnityTest]
        public IEnumerator FixConnectionsSheetEditsConnectionsOnly()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            MultiRoomPrototypeState state = controller.State;
            state.ConfigureSpaces(3);
            foreach (PrototypeArea area in state.Areas)
            {
                area.IsRegistered = true;
                area.TagId = "tag-" + area.Id;
            }
            state.Areas[2].IsRoi = true;
            state.SetLinked("space_02", "space_03", true); // Update map needs every space connected.
            state.Screen = PrototypeScreen.RoiSelection;
            controller.Coordinator.RefreshPresentation();
            yield return null;
            MultiRoomPrototypeScreenView roi = Screen(PrototypeScreen.RoiSelection);

            yield return Click("FixConnectionsButton");
            GameObject sheet = roi.Element("fixSheet").Target;
            Assert.IsTrue(sheet.activeInHierarchy);
            roi.Element("fixChip2").Button.onClick.Invoke(); // first row is open
            yield return null;
            Assert.IsTrue(state.AreLinked("space_01", "space_02"));
            roi.Element("fixUpdate").Button.onClick.Invoke();
            yield return null;
            Assert.IsFalse(sheet.activeSelf);
            Assert.IsTrue(state.AreLinked("space_01", "space_02"), "Update map keeps the change.");
            Assert.AreEqual(3, state.Areas.Count, "The sheet never changes the number of spaces.");
            Assert.IsTrue(state.Areas.All(area => area.IsRegistered && area.TagId == "tag-" + area.Id), "Tags stay the same.");
            Assert.IsTrue(state.Areas[2].IsRoi, "Picks stay the same.");
            Assert.AreEqual(PrototypeScreen.RoiSelection, state.Screen);

            yield return Click("FixConnectionsButton");
            roi.Element("fixChip2").Button.onClick.Invoke();
            yield return null;
            Assert.IsFalse(state.AreLinked("space_01", "space_02"));
            roi.Element("fixClose").Button.onClick.Invoke();
            yield return null;
            Assert.IsFalse(sheet.activeSelf);
            Assert.IsTrue(state.AreLinked("space_01", "space_02"), "Closing with X discards the edit.");
            Assert.AreEqual(3, state.Areas.Count);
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
            Assert.IsTrue(Screen(PrototypeScreen.SpaceCount).Element("validation").Target.activeSelf);
            SetInput(input, (controller.MaxSpaceCount + 1).ToString());
            yield return null;
            Assert.IsFalse(FooterPrimary().interactable);
            SetInput(input, "8");
            yield return null;
            Assert.IsFalse(Screen(PrototypeScreen.SpaceCount).Element("validation").Target.activeSelf);
            yield return FillNames(8, "A", "B", "C", "D", "E", "F", "G", "H");
            Assert.IsTrue(FooterPrimary().interactable);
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
            yield return ReachRegistration(5);
            MultiRoomPrototypeScreenView registration = Screen(PrototypeScreen.Registration);
            MakeOverflowing(registration);
            registration.ScrollRect.verticalNormalizedPosition = 0.37f;
            yield return ClickFooterPrimary(); // Register tag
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
        public IEnumerator CountChangeConfirmationCancelPreservesAndConfirmResetsButKeepsNames()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachRegistration(5);
            yield return ClickFooterPrimary(); // register first
            string originalTag = controller.State.CurrentArea.TagId;
            yield return Click("BackButton"); // registration index zero -> connections
            Assert.AreEqual(PrototypeScreen.Connections, controller.State.Screen);
            yield return Click("BackButton"); // connections -> count
            Assert.AreEqual(PrototypeScreen.SpaceCount, controller.State.Screen);
            Assert.AreEqual("Name1", Screen(PrototypeScreen.SpaceCount).Element("spaceName1").Input.text);

            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, "2");
            yield return null;
            yield return ClickFooterPrimary();
            Assert.IsTrue(controller.ModalLayer.activeSelf);
            StringAssert.Contains("tag registrations", controller.ModalBody.text);
            StringAssert.Contains("names you typed are kept", controller.ModalBody.text);

            yield return ClickModalSecondary();
            Assert.AreEqual(5, controller.State.Areas.Count);
            Assert.AreEqual(originalTag, controller.State.Areas[0].TagId);
            Assert.IsFalse(controller.ModalLayer.activeSelf);

            yield return ClickFooterPrimary();
            yield return ClickModalPrimary();
            Assert.AreEqual(PrototypeScreen.Connections, controller.State.Screen);
            Assert.AreEqual(2, controller.State.Areas.Count);
            CollectionAssert.AreEqual(new[] { "Name1", "Name2" }, controller.State.Areas.Select(space => space.Name),
                "Names survive a count change.");
            Assert.IsTrue(controller.State.Areas.All(space => !space.IsRegistered && string.IsNullOrEmpty(space.TagId)));
            Assert.IsTrue(controller.State.ConnectionsReferenceExistingSpaces());
        }

        [UnityTest]
        public IEnumerator NamesSurviveCountChangesWithoutDependentSetup()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachSpaceCount();
            MultiRoomPrototypeScreenView count = Screen(PrototypeScreen.SpaceCount);
            SetInput(count.Element("countInput").Input, "3");
            yield return null;
            yield return FillNames(3, "Bedroom", "Hallway", "Kitchen");
            count.Element("minus").Button.onClick.Invoke();
            yield return null;
            count.Element("plus").Button.onClick.Invoke();
            yield return null;
            Assert.AreEqual("Kitchen", count.Element("spaceName3").Input.text, "Removing and re-adding a field keeps its name.");
            count.Element("plus").Button.onClick.Invoke();
            yield return null;
            yield return FillNames(4, "Bedroom", "Hallway", "Kitchen", "Study");
            yield return ClickFooterPrimary();
            Assert.IsFalse(controller.ModalLayer.activeSelf, "Names alone never trigger the reset warning.");
            CollectionAssert.AreEqual(new[] { "Bedroom", "Hallway", "Kitchen", "Study" },
                controller.State.Areas.Select(space => space.Name));

            yield return Click("BackButton");
            SetInput(count.Element("countInput").Input, "2");
            yield return null;
            yield return ClickFooterPrimary();
            Assert.IsFalse(controller.ModalLayer.activeSelf);
            CollectionAssert.AreEqual(new[] { "Bedroom", "Hallway" }, controller.State.Areas.Select(space => space.Name));
        }

        [UnityTest]
        public IEnumerator RegistrationHasOneFooterActionAndTraversesAllConfiguredSpaces()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachRegistration(2);
            MultiRoomPrototypeScreenView registration = Screen(PrototypeScreen.Registration);

            Assert.AreEqual("Register tag", controller.Footer.PrimaryLabel.text);
            Assert.IsTrue(FooterPrimary().interactable);
            Assert.IsFalse(FooterSecondary().gameObject.activeSelf);
            Assert.AreEqual("Ready to register", registration.Element("detail").Text.text);
            Assert.AreEqual("Tap the back of your phone to the Name1 tag", registration.Element("registrationInstruction").Text.text);
            Assert.IsTrue(registration.Element("registrationReady").Target.activeSelf);
            Assert.IsFalse(registration.Element("registrationDone").Target.activeSelf);
            Assert.IsTrue(registration.Element("tagTip").Target.activeSelf);
            Assert.AreEqual(0, registration.GetComponentsInChildren<Button>(true)
                .Count(button => button.GetComponentInChildren<TMP_Text>(true)?.text.Contains("Register") == true));

            registration.Element("tagTip").Button.onClick.Invoke();
            yield return null;
            Assert.IsTrue(registration.Element("tagTipBody").Target.activeSelf);

            yield return ClickFooterPrimary();
            Assert.AreEqual("Save & next", controller.Footer.PrimaryLabel.text);
            Assert.AreEqual("Register again", controller.Footer.SecondaryLabel.text);
            Assert.AreEqual("Space registered", registration.Element("detail").Text.text);
            Assert.IsTrue(registration.Element("registrationDone").Target.activeSelf);
            StringAssert.StartsWith("Tag •••• ", registration.Element("registrationIdentifier").Text.text);
            StringAssert.Contains("Name1's doorway", registration.Element("tagWarning").Text.text);
            string tag = controller.State.CurrentArea.TagId;
            SetInput(registration.Element("spaceInput").Input, "Renamed after tag");
            yield return null;
            Assert.AreEqual(tag, controller.State.CurrentArea.TagId);
            Assert.IsTrue(controller.State.CurrentArea.IsRegistered);
            yield return ClickFooterPrimary();
            Assert.AreEqual(1, controller.State.RegistrationIndex);
            Assert.AreEqual("Register tag", controller.Footer.PrimaryLabel.text);
            yield return RegisterAndSave();
            Assert.AreEqual(PrototypeScreen.AreaReview, controller.State.Screen);
        }

        [UnityTest]
        public IEnumerator SavedSpacesAreNeverPassThrough()
        {
            yield return LoadPrototype();
            MultiRoomPrototypeController controller = Controller();
            yield return ReachRegistration(2);
            controller.State.Areas[0].IsTransit = true; // e.g. data from an older setup
            controller.State.Areas[1].IsTransit = true;
            yield return RegisterAndSave();
            yield return RegisterAndSave();
            Assert.AreEqual(PrototypeScreen.AreaReview, controller.State.Screen);
            Assert.IsTrue(controller.State.Areas.All(space => !space.IsTransit));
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
            yield return ClickFooterPrimary(); // connection -> map guide
            yield return ClickFooterPrimary(); // map guide -> count
        }

        private static IEnumerator ReachRegistration(int count)
        {
            yield return ReachSpaceCount();
            SetInput(Screen(PrototypeScreen.SpaceCount).Element("countInput").Input, count.ToString());
            yield return null;
            yield return FillNames(count, Enumerable.Range(1, count).Select(index => "Name" + index).ToArray());
            yield return ClickFooterPrimary(); // count -> connections
            Assert.AreEqual(PrototypeScreen.Connections, Controller().State.Screen);
            LinkInAChain(Controller());
            yield return null;
            yield return ClickFooterPrimary(); // Done -> registration
            Assert.AreEqual(PrototypeScreen.Registration, Controller().State.Screen);
        }

        // Done needs every space connected to at least one other; link them space 1 to 2 to 3 and so on.
        private static void LinkInAChain(MultiRoomPrototypeController controller)
        {
            var areas = controller.State.Areas;
            for (int index = 1; index < areas.Count; index++)
                controller.State.SetLinked(areas[index - 1].Id, areas[index].Id, true);
            controller.Coordinator.RefreshPresentation();
        }

        private static IEnumerator FillNames(int count, params string[] names)
        {
            MultiRoomPrototypeScreenView view = Screen(PrototypeScreen.SpaceCount);
            for (int index = 0; index < names.Length && index < count; index++)
                SetInput(view.Element($"spaceName{index + 1}").Input, names[index]);
            yield return null;
        }

        private static IEnumerator RegisterAndSave()
        {
            Assert.AreEqual("Register tag", Controller().Footer.PrimaryLabel.text);
            yield return ClickFooterPrimary(); // Register tag
            Assert.AreEqual("Save & next", Controller().Footer.PrimaryLabel.text);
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
