#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using Newtonsoft.Json;
using NINA.Astrometry.Interfaces;
using NINA.Core.Model;
using NINA.Core.Utility.Notification;
using NINA.Equipment.Interfaces.Mediator;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.ModelManagement;
using NINA.Sequencer.SequenceItem;
using NINA.Sequencer.Validations;
using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.ComponentModel.Composition;
using System.Linq;
using System.Threading;
using System.Threading.Tasks;

namespace NINA.Joko.Plugin.TenMicron.SequenceItems {

    [ExportMetadata("Name", "Build Golden Spiral Model")]
    [ExportMetadata("Description", "Builds a full sky model using a Golden Spiral")]
    [ExportMetadata("Icon", "BuildSVG")]
    [ExportMetadata("Category", "10 Micron")]
    [Export(typeof(ISequenceItem))]
    [JsonObject(MemberSerialization.OptIn)]
    public class BuildGoldenSpiralModel : SequenceItem, IValidatable {

        [ImportingConstructor]
        public BuildGoldenSpiralModel(INighttimeCalculator nighttimeCalculator, ICameraMediator cameraMediator) : this(TenMicronPlugin.TenMicronOptions, TenMicronPlugin.MountMediator, TenMicronPlugin.MountModelBuilderMediator, TenMicronPlugin.ModelPointGenerator, nighttimeCalculator, cameraMediator) {
        }

        public BuildGoldenSpiralModel(ITenMicronOptions options, IMountMediator mountMediator, IMountModelBuilderMediator mountModelBuilderMediator, IModelPointGenerator modelPointGenerator, INighttimeCalculator nighttimeCalculator, ICameraMediator cameraMediator) {
            this.options = options;
            this.mountMediator = mountMediator;
            this.mountModelBuilderMediator = mountModelBuilderMediator;
            this.modelPointGenerator = modelPointGenerator;
            this.nighttimeCalculator = nighttimeCalculator;
            this.cameraMediator = cameraMediator;
            this.goldenSpiralPointCount = options.GoldenSpiralStarCount;
        }

        private BuildGoldenSpiralModel(BuildGoldenSpiralModel cloneMe) : this(cloneMe.options, cloneMe.mountMediator, cloneMe.mountModelBuilderMediator, cloneMe.modelPointGenerator, cloneMe.nighttimeCalculator, cloneMe.cameraMediator) {
            CopyMetaData(cloneMe);
        }

        public override object Clone() {
            var cloned = new BuildGoldenSpiralModel(this) {
                MaxFailedPoints = MaxFailedPoints,
                BuilderNumRetries = BuilderNumRetries,
                MaxPointRMS = MaxPointRMS,
                // The count may exceed the connected mount's limit, which Validate reports
                SavedGoldenSpiralPointCount = GoldenSpiralPointCount
            };
            return cloned;
        }

        private readonly ITenMicronOptions options;
        private readonly IMountMediator mountMediator;
        private readonly IMountModelBuilderMediator mountModelBuilderMediator;
        private readonly IModelPointGenerator modelPointGenerator;
        private readonly INighttimeCalculator nighttimeCalculator;
        private readonly ICameraMediator cameraMediator;
        private IList<string> issues = new List<string>();

        public IList<string> Issues {
            get => issues;
            set {
                issues = value;
                RaisePropertyChanged();
            }
        }

        private double maxPointRMS;

        [JsonProperty]
        public double MaxPointRMS {
            get => maxPointRMS;
            set {
                if (maxPointRMS != value) {
                    maxPointRMS = value;
                    RaisePropertyChanged();
                }
            }
        }

        private int builderNumRetries;

        [JsonProperty]
        public int BuilderNumRetries {
            get => builderNumRetries;
            set {
                if (builderNumRetries != value) {
                    builderNumRetries = value;
                    RaisePropertyChanged();
                }
            }
        }

        private int maxFailedPoints;

        [JsonProperty]
        public int MaxFailedPoints {
            get => maxFailedPoints;
            set {
                if (maxFailedPoints != value) {
                    maxFailedPoints = value;
                    RaisePropertyChanged();
                }
            }
        }

        private int goldenSpiralPointCount;

        public int GoldenSpiralPointCount {
            get => goldenSpiralPointCount;
            set {
                if (goldenSpiralPointCount != value) {
                    var maxPoints = modelPointGenerator.MaxPoints;
                    if (value < 3 || value > maxPoints) {
                        throw new ArgumentException($"GoldenSpiralPointCount must be between 3 and {maxPoints}, inclusive", nameof(GoldenSpiralPointCount));
                    }
                    SavedGoldenSpiralPointCount = value;
                }
            }
        }

        // Saved sequences load whatever the mount connected at the time, so this accepts any count
        [JsonProperty(nameof(GoldenSpiralPointCount))]
        private int SavedGoldenSpiralPointCount {
            get => goldenSpiralPointCount;
            set {
                if (goldenSpiralPointCount != value) {
                    goldenSpiralPointCount = value;
                    RaisePropertyChanged(nameof(GoldenSpiralPointCount));
                    UpdateModelPoints();
                }
            }
        }

        private int modelPointCount;

        public int ModelPointCount {
            get => modelPointCount;
            set {
                if (modelPointCount != value) {
                    modelPointCount = value;
                    RaisePropertyChanged();
                }
            }
        }

        public override async Task Execute(IProgress<ApplicationStatus> progress, CancellationToken token) {
            var modelBuilderOptions = new ModelBuilderOptions() {
                WestToEastSorting = options.WestToEastSorting,
                NumRetries = BuilderNumRetries,
                MaxPointRMS = MaxPointRMS > 0 ? MaxPointRMS : double.PositiveInfinity,
                MinimizeDomeMovement = options.MinimizeDomeMovementEnabled,
                AllowBlindSolves = options.AllowBlindSolves,
                MaxConcurrency = options.MaxConcurrency,
                DomeShutterWidth_mm = options.DomeShutterWidth_mm,
                MaxFailedPoints = MaxFailedPoints,
                RemoveHighRMSPointsAfterBuild = options.RemoveHighRMSPointsAfterBuild,
                PlateSolveSubframePercentage = options.PlateSolveSubframePercentage,
                DisableRefractionCorrection = options.DisableRefractionCorrection
            };

            if (!await mountModelBuilderMediator.BuildModel(ModelPoints, modelBuilderOptions, token)) {
                throw new Exception("10u model build failed");
            }
        }

        private ImmutableList<ModelPoint> ModelPoints = ImmutableList.Create<ModelPoint>();
        private bool pointCountExceededLimit;

        private void UpdateModelPoints() {
            try {
                ModelPoints = mountModelBuilderMediator.GenerateGoldenSpiral(this.GoldenSpiralPointCount);
                ModelPointCount = ModelPoints.Count(p => p.ModelPointState == ModelPointStateEnum.Generated);
            } catch (Exception e) {
                Notification.ShowError($"Failed to generate golden spiral points: {e.Message}");
            }
        }

        public bool Validate() {
            var i = new List<string>();
            if (!mountMediator.GetInfo().Connected) {
                i.Add("10u mount not connected");
            }
            if (!ModelBuilder.UsesInstantMockExposures(mountMediator, options) && !cameraMediator.GetInfo().Connected) {
                i.Add("Camera not connected");
            }
            var maxPoints = modelPointGenerator.MaxPoints;
            if (GoldenSpiralPointCount > maxPoints) {
                pointCountExceededLimit = true;
                i.Add($"The connected mount supports at most {maxPoints} points, but {GoldenSpiralPointCount} are requested");
            } else if (pointCountExceededLimit) {
                // Generation failed while over the limit, such as before a mount with a higher limit was connected
                pointCountExceededLimit = false;
                UpdateModelPoints();
            }
            if (ModelPoints.Count < 3) {
                i.Add($"Model builds require at least 3 points. Only {ModelPoints.Count} points were generated");
            }

            Issues = i;
            return i.Count == 0;
        }

        public override void AfterParentChanged() {
            if (this.Parent != null) {
                UpdateModelPoints();
            }
        }

        public override string ToString() {
            return $"Category: {Category}, Item: {nameof(BuildGoldenSpiralModel)}, GoldenSpiralPointCount: {GoldenSpiralPointCount}, NumRetries: {BuilderNumRetries}, MaxFailedPoints: {MaxFailedPoints}, MaxPointRMS: {MaxPointRMS}";
        }
    }
}