#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using NINA.Astrometry;
using NINA.Core.Enum;
using NINA.Core.Utility;
using NINA.Core.Utility.Notification;
using NINA.Equipment.Interfaces;
using NINA.Joko.Plugin.TenMicron.Interfaces;
using NINA.Joko.Plugin.TenMicron.Model;
using NINA.Joko.Plugin.TenMicron.Utility;
using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Threading;
using System.Threading.Tasks;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// A pretend 10Micron mount: a telescope simulator whose raw commands are answered by <see cref="TenMicronCommandEmulator"/>.
    /// Everything that isn't identity, connecting, slewing to coordinates, or a raw command is forwarded to the simulator.
    /// </summary>
    public class MockTelescope : ITelescope {
        public const string SimulatorProgId = "ASCOM.Simulator.Telescope";
        public const string MockMountName = "10u Mock Mount";

        private readonly ITelescope inner;
        private readonly ITenMicronOptions options;
        private readonly MockMountState state;
        private TenMicronCommandEmulator emulator;
        private MockSlewModeEnum slewMode;

        // The simulator takes a moment to report that tracking has been enabled
        private const int TrackingPollMilliseconds = 50;

        private const int TrackingPollAttempts = 10;
        private const int SyncRetryMilliseconds = 150;
        private bool instantSlewWarningShown;

        public MockTelescope(ITelescope inner, ITenMicronOptions options, MockMountState state = null) {
            this.inner = inner;
            this.options = options;
            this.state = state ?? new MockMountState();
        }

        public string Id => MountUtility.MockMountDeviceId;
        public string Name => MockMountName;
        public string DisplayName => MockMountName;

        public async Task<bool> Connect(CancellationToken token) {
            bool connected;
            try {
                connected = await inner.Connect(token);
            } catch (Exception e) {
                Logger.Error($"Failed to connect to {SimulatorProgId}", e);
                connected = false;
            }

            if (!connected) {
                Notification.ShowError($"{MockMountName} failed to connect to {SimulatorProgId}. Make sure the ASCOM telescope simulator is installed");
                return false;
            }

            if (!Version.TryParse(options.MockFirmwareVersion, out var firmwareVersion)) {
                Logger.Error($"{MockMountName} has an unreadable firmware version: {options.MockFirmwareVersion}");
                Notification.ShowError($"{MockMountName} cannot connect because its firmware version \"{options.MockFirmwareVersion}\" is not a version number such as 3.2.0");
                inner.Disconnect();
                return false;
            }

            try {
                inner.TrackingEnabled = true;
            } catch (Exception e) {
                Logger.Warning($"{MockMountName} failed to enable tracking: {e.Message}");
            }

            slewMode = options.MockSlewMode;
            emulator = state.GetEmulator(
                new MockMountSimulatorAdapter(inner),
                options.MockModelName,
                firmwareVersion,
                options.MockMaxModelPoints);
            return true;
        }

        public Task<bool> SlewToCoordinates(Coordinates coordinates, CancellationToken token) {
            if (slewMode == MockSlewModeEnum.Simulator) {
                return inner.SlewToCoordinates(coordinates, token);
            }
            return JumpTo(coordinates, token);
        }

        private async Task<bool> JumpTo(Coordinates coordinates, CancellationToken token) {
            try {
                if (inner.AtPark) {
                    Logger.Warning($"{MockMountName} cannot slew while parked");
                    return false;
                }

                if (await TrySyncTo(coordinates, token)) {
                    return true;
                }
            } catch (OperationCanceledException) {
                return false;
            } catch (Exception e) {
                Logger.Error($"{MockMountName} failed to sync the simulator to {coordinates}", e);
            }

            // The simulator did not jump. NINA ignores a failed slew, so leaving the simulator where it
            // was would silently record every model point at the same position. Slew there for real instead.
            WarnInstantSlewUnavailable();
            return await inner.SlewToCoordinates(coordinates, token);
        }

        private async Task<bool> TrySyncTo(Coordinates coordinates, CancellationToken token) {
            // A slew starts tracking, and the simulator refuses to sync without it
            inner.TrackingEnabled = true;
            for (var attempt = 0; attempt < TrackingPollAttempts && !inner.TrackingEnabled; attempt++) {
                await Task.Delay(TrackingPollMilliseconds, token);
            }

            if (inner.Sync(coordinates)) {
                return true;
            }
            await Task.Delay(SyncRetryMilliseconds, token);
            return inner.Sync(coordinates);
        }

        private void WarnInstantSlewUnavailable() {
            var reason = $"the simulator refused to sync. Check that \"Can Sync\" is enabled in the {SimulatorProgId} setup";
            Logger.Warning($"{MockMountName} could not jump instantly because {reason}. Slewing the simulator instead");
            if (!instantSlewWarningShown) {
                instantSlewWarningShown = true;
                Notification.ShowWarning($"{MockMountName} cannot slew instantly because {reason}. Using timed simulator slews instead");
            }
        }

        public string SendCommandString(string command, bool raw = true) => Emulator.HandleString(command);

        public bool SendCommandBool(string command, bool raw = true) => Emulator.HandleBool(command);

        public void SendCommandBlind(string command, bool raw = true) => Emulator.HandleBlind(command);

        // 10u commands are never forwarded to the simulator, which would not understand them
        private TenMicronCommandEmulator Emulator => emulator != null && inner.Connected
            ? emulator
            : throw new InvalidOperationException($"{MockMountName} is not connected");

        #region "Forwarded to the simulator"

        public event PropertyChangedEventHandler PropertyChanged {
            add {
                if (propertyChanged == null) {
                    inner.PropertyChanged += Inner_PropertyChanged;
                }
                propertyChanged += value;
            }
            remove {
                propertyChanged -= value;
                if (propertyChanged == null) {
                    inner.PropertyChanged -= Inner_PropertyChanged;
                }
            }
        }

        private PropertyChangedEventHandler propertyChanged;

        private void Inner_PropertyChanged(object sender, PropertyChangedEventArgs e) => propertyChanged?.Invoke(this, e);

        public bool HasSetupDialog => inner.HasSetupDialog;
        public string Category => inner.Category;
        public bool Connected => inner.Connected;
        public string Description => inner.Description;
        public string DriverInfo => inner.DriverInfo;
        public string DriverVersion => inner.DriverVersion;
        public IList<string> SupportedActions => inner.SupportedActions;
        public Coordinates Coordinates => inner.Coordinates;
        public double RightAscension => inner.RightAscension;
        public string RightAscensionString => inner.RightAscensionString;
        public double Declination => inner.Declination;
        public string DeclinationString => inner.DeclinationString;
        public double SiderealTime => inner.SiderealTime;
        public string SiderealTimeString => inner.SiderealTimeString;
        public double Altitude => inner.Altitude;
        public string AltitudeString => inner.AltitudeString;
        public double Azimuth => inner.Azimuth;
        public string AzimuthString => inner.AzimuthString;
        public double HoursToMeridian => inner.HoursToMeridian;
        public string HoursToMeridianString => inner.HoursToMeridianString;
        public double TimeToMeridianFlip => inner.TimeToMeridianFlip;
        public string TimeToMeridianFlipString => inner.TimeToMeridianFlipString;
        public double PrimaryMovingRate { get => inner.PrimaryMovingRate; set => inner.PrimaryMovingRate = value; }
        public double SecondaryMovingRate { get => inner.SecondaryMovingRate; set => inner.SecondaryMovingRate = value; }
        public PierSide SideOfPier => inner.SideOfPier;
        public bool CanSetTrackingEnabled => inner.CanSetTrackingEnabled;
        public bool TrackingEnabled { get => inner.TrackingEnabled; set => inner.TrackingEnabled = value; }
        public IList<TrackingMode> TrackingModes => inner.TrackingModes;
        public TrackingRate TrackingRate => inner.TrackingRate;
        public TrackingMode TrackingMode { get => inner.TrackingMode; set => inner.TrackingMode = value; }
        public double SiteLatitude { get => inner.SiteLatitude; set => inner.SiteLatitude = value; }
        public double SiteLongitude { get => inner.SiteLongitude; set => inner.SiteLongitude = value; }
        public double SiteElevation { get => inner.SiteElevation; set => inner.SiteElevation = value; }
        public bool AtHome => inner.AtHome;
        public bool CanFindHome => inner.CanFindHome;
        public bool AtPark => inner.AtPark;
        public bool CanPark => inner.CanPark;
        public bool CanUnpark => inner.CanUnpark;
        public bool CanSetPark => inner.CanSetPark;
        public Epoch EquatorialSystem => inner.EquatorialSystem;
        public bool HasUnknownEpoch => inner.HasUnknownEpoch;
        public Coordinates TargetCoordinates => inner.TargetCoordinates;
        public PierSide? TargetSideOfPier => inner.TargetSideOfPier;
        public bool Slewing => inner.Slewing;
        public double GuideRateRightAscensionArcsecPerSec => inner.GuideRateRightAscensionArcsecPerSec;
        public double GuideRateDeclinationArcsecPerSec => inner.GuideRateDeclinationArcsecPerSec;
        public bool CanMovePrimaryAxis => inner.CanMovePrimaryAxis;
        public bool CanMoveSecondaryAxis => inner.CanMoveSecondaryAxis;
        public bool CanSetDeclinationRate => inner.CanSetDeclinationRate;
        public bool CanSetRightAscensionRate => inner.CanSetRightAscensionRate;
        public AlignmentMode AlignmentMode => inner.AlignmentMode;
        public bool CanPulseGuide => inner.CanPulseGuide;
        public bool IsPulseGuiding => inner.IsPulseGuiding;
        public bool CanSetPierSide => inner.CanSetPierSide;
        public bool CanSlew => inner.CanSlew;
        public bool CanSlewAltAz => inner.CanSlewAltAz;
        public DateTime UTCDate => inner.UTCDate;

        public void Disconnect() => inner.Disconnect();

        public void SetupDialog() => inner.SetupDialog();

        public string Action(string actionName, string actionParameters) => inner.Action(actionName, actionParameters);

        public IList<(double, double)> GetAxisRates(TelescopeAxes axis) => inner.GetAxisRates(axis);

        public Task<bool> MeridianFlip(Coordinates targetCoordinates, CancellationToken token) => inner.MeridianFlip(targetCoordinates, token);

        public void MoveAxis(TelescopeAxes axis, double rate) => inner.MoveAxis(axis, rate);

        public void PulseGuide(GuideDirections direction, int duration) => inner.PulseGuide(direction, duration);

        public Task Park(CancellationToken token) => inner.Park(token);

        public void Setpark() => inner.Setpark();

        public Task<bool> SlewToAltAz(TopocentricCoordinates coordinates, CancellationToken token) => inner.SlewToAltAz(coordinates, token);

        public void StopSlew() => inner.StopSlew();

        public bool Sync(Coordinates coordinates) => inner.Sync(coordinates);

        public Task Unpark(CancellationToken token) => inner.Unpark(token);

        public void SetCustomTrackingRate(double rightAscensionRate, double declinationRate) => inner.SetCustomTrackingRate(rightAscensionRate, declinationRate);

        public Task FindHome(CancellationToken token) => inner.FindHome(token);

        public PierSide DestinationSideOfPier(Coordinates coordinates) => inner.DestinationSideOfPier(coordinates);

        #endregion "Forwarded to the simulator"
    }
}
