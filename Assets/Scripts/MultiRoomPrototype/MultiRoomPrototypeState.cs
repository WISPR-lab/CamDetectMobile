using System;
using System.Collections.Generic;
using System.Linq;

namespace CamDetect.MultiRoomPrototype
{
    public enum PrototypeScreen
    {
        Welcome,
        Method,
        Connection,
        SpaceCount,
        Registration,
        AreaReview,
        Connections,
        RoiSelection,
        Groups,
        Readiness,
        Baseline,
        ActionReady,
        ActionActive,
        WrongTag,
        Ambiguity,
        Complete,
        ComponentReference,
        // Redesign v2: appended (Unity serializes enum values as integers).
        MapGuide
    }

    public enum PrototypeActionMethod
    {
        ArButton,
        QrCode,
        NfcTag
    }

    [Serializable]
    public sealed class PrototypeArea
    {
        public string Id;
        public string Name;
        public bool IsTransit;
        public string TagId;
        public bool IsRegistered;
        public bool IsRoi;
        public int Group;

        public PrototypeArea(string id, string name, bool isTransit = false, bool isRoi = false)
        {
            Id = id;
            Name = name;
            IsTransit = isTransit;
            IsRoi = isRoi;
            TagId = string.Empty;
        }
    }

    [Serializable]
    public sealed class PrototypeConnection
    {
        public string FromId;
        public string ToId;
        public bool DoorOrOpenBoundary;
        public bool RequiredPassThrough;
        public bool VisibleFromEachOther;

        public bool IsConnected => DoorOrOpenBoundary || RequiredPassThrough || VisibleFromEachOther;

        public PrototypeConnection(
            string fromId,
            string toId,
            bool doorOrOpenBoundary = false,
            bool requiredPassThrough = false,
            bool visibleFromEachOther = false)
        {
            FromId = fromId;
            ToId = toId;
            DoorOrOpenBoundary = doorOrOpenBoundary;
            RequiredPassThrough = requiredPassThrough;
            VisibleFromEachOther = visibleFromEachOther;
        }

        public bool Connects(string firstId, string secondId)
        {
            return (FromId == firstId && ToId == secondId) ||
                   (FromId == secondId && ToId == firstId);
        }
    }

    /// <summary>
    /// UI-only study state. It deliberately contains no references to the one-room
    /// timer, action sources, AR, NFC, QR, HTTP, Bluetooth, or analysis code.
    /// </summary>
    public sealed class MultiRoomPrototypeState
    {
        public const int DefaultSpaceCount = 5;
        public const int RepetitionsPerArea = 4;

        public readonly List<PrototypeArea> Areas = new();
        public readonly List<PrototypeConnection> Connections = new();

        public PrototypeScreen Screen { get; set; } = PrototypeScreen.Welcome;
        public PrototypeScreen RecoveryReturnScreen { get; set; } = PrototypeScreen.ActionReady;
        public PrototypeActionMethod Method { get; set; } = PrototypeActionMethod.NfcTag;
        public int RegistrationIndex { get; set; }
        public int ConnectionIndex { get; set; }
        public bool WholeHome { get; set; }
        public bool ConnectionChecked { get; set; }
        public bool GraphReviewVisible { get; set; }
        public bool SessionStarted { get; set; }
        public bool ActionActive { get; set; }
        public bool TransitCheckStarted { get; set; }
        public int MistakeCount { get; private set; }
        public int ActiveAreaIndex { get; private set; }
        public int CurrentRepetition { get; private set; }
        public int CompletedActionCount { get; private set; }

        private int nextSpaceOrdinal = 1;

        public PrototypeArea CurrentArea => Areas.Count == 0
            ? null
            : Areas[Math.Max(0, Math.Min(RegistrationIndex, Areas.Count - 1))];

        public PrototypeArea ActiveArea => Areas.Count == 0
            ? null
            : Areas[Math.Max(0, Math.Min(ActiveAreaIndex, Areas.Count - 1))];

        public PrototypeConnection CurrentConnection => Connections.Count == 0
            ? null
            : Connections[Math.Max(0, Math.Min(ConnectionIndex, Connections.Count - 1))];

        public IReadOnlyList<PrototypeArea> TargetAreas => Areas
            .Where(area => !area.IsTransit && (WholeHome || area.IsRoi))
            .ToList();

        public int TargetCount => TargetAreas.Count;
        public int RoundCount => Areas.Count == 0 ? 0 : Areas.Max(area => area.Group);
        public int CurrentRound => ActiveArea != null && ActiveArea.Group > 0 ? ActiveArea.Group : 1;
        public int TotalActionCount => TargetCount * RepetitionsPerArea;
        public int CurrentRoundActionCount => Areas.Count(area => area.Group == CurrentRound) * RepetitionsPerArea;
        public int CompletedInCurrentRound => Areas
            .Where(area => area.Group > 0 && area.Group < CurrentRound)
            .Sum(_ => RepetitionsPerArea) == 0
                ? CompletedActionCount
                : Math.Max(0, CompletedActionCount - Areas
                    .Where(area => area.Group > 0 && area.Group < CurrentRound)
                    .Sum(_ => RepetitionsPerArea));

        public bool HasDependentSetupData =>
            // Redesign v2: names are typed on the space count screen and survive count changes,
            // so a custom name is no longer dependent setup data.
            Areas.Any(area =>
                area.IsRegistered || !string.IsNullOrEmpty(area.TagId) ||
                area.IsTransit || area.IsRoi || area.Group != 0) ||
            Connections.Any(connection => connection.IsConnected) ||
            SessionStarted || ActionActive || TransitCheckStarted ||
            CompletedActionCount > 0 || MistakeCount > 0;

        public bool CanSimulateWrongTag => TryGetDetectedWrongArea(out _);

        public IReadOnlyList<PrototypeArea> TransitAreasForActiveArea
        {
            get
            {
                if (ActiveArea == null)
                    return Array.Empty<PrototypeArea>();

                return Connections
                    .Where(connection => connection.IsConnected &&
                        (connection.FromId == ActiveArea.Id || connection.ToId == ActiveArea.Id))
                    .Select(connection => FindArea(connection.FromId == ActiveArea.Id
                        ? connection.ToId
                        : connection.FromId))
                    .Where(area => area != null && area.IsTransit)
                    .Distinct()
                    .ToList();
            }
        }

        public MultiRoomPrototypeState()
        {
            Reset();
        }

        public void Reset()
        {
            Screen = PrototypeScreen.Welcome;
            RecoveryReturnScreen = PrototypeScreen.ActionReady;
            Method = PrototypeActionMethod.NfcTag;
            ConnectionChecked = false;
            ConfigureSpaces(DefaultSpaceCount);
        }

        /// <summary>
        /// Authoritative destructive space-list operation. Every participant-owned
        /// setup choice is cleared so no stale registration, relationship, ROI,
        /// grouping, or live-session reference can survive a count change.
        /// </summary>
        public void ConfigureSpaces(int count)
        {
            if (count < 1)
                throw new ArgumentOutOfRangeException(nameof(count), "At least one space is required.");

            Areas.Clear();
            for (int ordinal = 1; ordinal <= count; ordinal++)
                Areas.Add(CreateDefaultSpace(ordinal));

            nextSpaceOrdinal = count + 1;
            RebuildConnectionChoices();
            ResetDependentProgress();
        }

        /// <summary>
        /// Redesign v2: copies names typed on the space count screen onto the spaces in order.
        /// Blank entries keep the current name. Never changes the space count or any other setup data.
        /// </summary>
        public void ApplySpaceNames(IReadOnlyList<string> names)
        {
            if (names == null)
                return;
            for (int index = 0; index < Areas.Count && index < names.Count; index++)
            {
                string name = names[index]?.Trim();
                if (!string.IsNullOrEmpty(name))
                    Areas[index].Name = name;
            }
        }

        public static bool IsDefaultSpaceName(string name, int ordinal)
        {
            return name == $"space{ordinal}";
        }

        /// <summary>Redesign v2: links are two-way and only set "connected through a door or open space".</summary>
        public bool AreLinked(string firstId, string secondId)
        {
            PrototypeConnection connection = Connections.FirstOrDefault(item => item.Connects(firstId, secondId));
            return connection != null && connection.DoorOrOpenBoundary;
        }

        public void SetLinked(string firstId, string secondId, bool linked)
        {
            PrototypeConnection connection = Connections.FirstOrDefault(item => item.Connects(firstId, secondId));
            if (connection == null)
                return;
            connection.DoorOrOpenBoundary = linked;
        }

        public void ResetRegistration()
        {
            RegistrationIndex = 0;
            foreach (PrototypeArea area in Areas)
            {
                area.TagId = string.Empty;
                area.IsRegistered = false;
            }
        }

        public PrototypeArea AddArea()
        {
            int ordinal = nextSpaceOrdinal++;
            var area = CreateDefaultSpace(ordinal);
            Areas.Add(area);
            AddMissingConnectionChoices();
            RegistrationIndex = Areas.Count - 1;
            ResetGroupingAndSessionProgress();
            return area;
        }

        public PrototypeArea FindArea(string id)
        {
            return Areas.FirstOrDefault(area => area.Id == id);
        }

        public bool ConnectionsReferenceExistingSpaces()
        {
            var ids = new HashSet<string>(Areas.Select(area => area.Id));
            return Connections.All(connection =>
                connection.FromId != connection.ToId &&
                ids.Contains(connection.FromId) && ids.Contains(connection.ToId));
        }

        public bool TryGetDetectedWrongArea(out PrototypeArea detected)
        {
            PrototypeArea active = ActiveArea;
            detected = Areas.FirstOrDefault(area =>
                area != active && area.IsRegistered && !string.IsNullOrEmpty(area.TagId));
            return detected != null;
        }

        public bool TryBuildGroups(out string error)
        {
            List<PrototypeArea> targets = TargetAreas.ToList();
            if (targets.Count == 0)
            {
                error = "Select at least one Region of Interest.";
                return false;
            }

            foreach (PrototypeArea area in Areas)
                area.Group = 0;

            foreach (PrototypeArea area in targets)
            {
                var unavailable = new HashSet<int>();
                foreach (PrototypeArea other in targets)
                {
                    if (other.Group > 0 && AreasConflict(area.Id, other.Id))
                        unavailable.Add(other.Group);
                }

                int group = 1;
                while (unavailable.Contains(group))
                    group++;
                area.Group = group;
            }

            ActiveAreaIndex = Areas.IndexOf(targets[0]);
            CurrentRepetition = 1;
            CompletedActionCount = 0;
            error = string.Empty;
            return true;
        }

        public bool AreasConflict(string firstId, string secondId)
        {
            if (firstId == secondId)
                return false;

            if (Connections.Any(connection => connection.IsConnected && connection.Connects(firstId, secondId)))
                return true;

            foreach (PrototypeArea safeSpace in Areas.Where(area => area.IsTransit))
            {
                bool firstUsesSafe = Connections.Any(connection =>
                    connection.RequiredPassThrough && connection.Connects(firstId, safeSpace.Id));
                bool secondUsesSafe = Connections.Any(connection =>
                    connection.RequiredPassThrough && connection.Connects(secondId, safeSpace.Id));
                if (firstUsesSafe && secondUsesSafe)
                    return true;
            }

            return false;
        }

        public void StartSession()
        {
            SessionStarted = true;
            ActionActive = false;
            Screen = PrototypeScreen.Baseline;
        }

        // Used only after a production interruption has been safely archived.
        // Keep the reviewed layout and registered tags, but no old run counters.
        public void ResetArchivedExperimentProgress()
        {
            SessionStarted = false; ActionActive = false; TransitCheckStarted = false;
            MistakeCount = 0; ActiveAreaIndex = 0; CurrentRepetition = 1; CompletedActionCount = 0;
        }

        // Explicit local-validation progress. The coordinator owns its separate schedule;
        // normal study repetition constants and mock transitions remain unchanged.
        public void SetDeviceValidationProgress(string spaceId, int repetition, int completed, PrototypeScreen screen)
        {
            int index = Areas.FindIndex(a => a.Id == spaceId);
            if (index < 0) throw new ArgumentException("Unknown stable space ID", nameof(spaceId));
            ActiveAreaIndex = index; CurrentRepetition = repetition; CompletedActionCount = completed;
            ActionActive = false; Screen = screen;
        }

        public void StartAction()
        {
            ActionActive = true;
            Screen = PrototypeScreen.ActionActive;
        }

        public void FinishAction()
        {
            ActionActive = false;
            Screen = PrototypeScreen.Ambiguity;
        }

        public void CompleteCurrentAction()
        {
            ActionActive = false;
            TransitCheckStarted = false;
            CompletedActionCount = Math.Min(TotalActionCount, CompletedActionCount + 1);

            if (CurrentRepetition < RepetitionsPerArea)
            {
                CurrentRepetition++;
                Screen = PrototypeScreen.Baseline;
                return;
            }

            List<PrototypeArea> targets = TargetAreas
                .OrderBy(area => area.Group)
                .ThenBy(area => Areas.IndexOf(area))
                .ToList();
            int activePosition = targets.IndexOf(ActiveArea);
            if (activePosition >= 0 && activePosition + 1 < targets.Count)
            {
                ActiveAreaIndex = Areas.IndexOf(targets[activePosition + 1]);
                CurrentRepetition = 1;
                Screen = PrototypeScreen.Baseline;
            }
            else
            {
                StopSession();
            }
        }

        public void StopSession()
        {
            ActionActive = false;
            SessionStarted = false;
            Screen = PrototypeScreen.Complete;
        }

        public void ReportMistake()
        {
            MistakeCount++;
            ActionActive = false;
            Screen = PrototypeScreen.ActionReady;
        }

        private static PrototypeArea CreateDefaultSpace(int ordinal)
        {
            return new PrototypeArea($"space_{ordinal:00}", $"space{ordinal}");
        }

        private void RebuildConnectionChoices()
        {
            Connections.Clear();
            AddMissingConnectionChoices();
        }

        private void AddMissingConnectionChoices()
        {
            for (int first = 0; first < Areas.Count; first++)
            {
                for (int second = first + 1; second < Areas.Count; second++)
                {
                    string firstId = Areas[first].Id;
                    string secondId = Areas[second].Id;
                    if (!Connections.Any(connection => connection.Connects(firstId, secondId)))
                        Connections.Add(new PrototypeConnection(firstId, secondId));
                }
            }
            ConnectionIndex = Math.Max(0, Math.Min(ConnectionIndex, Math.Max(0, Connections.Count - 1)));
        }

        private void ResetDependentProgress()
        {
            RegistrationIndex = 0;
            ConnectionIndex = 0;
            WholeHome = false;
            GraphReviewVisible = false;
            ResetGroupingAndSessionProgress();
        }

        private void ResetGroupingAndSessionProgress()
        {
            foreach (PrototypeArea area in Areas)
                area.Group = 0;
            SessionStarted = false;
            ActionActive = false;
            TransitCheckStarted = false;
            MistakeCount = 0;
            ActiveAreaIndex = 0;
            CurrentRepetition = 1;
            CompletedActionCount = 0;
        }
    }
}
