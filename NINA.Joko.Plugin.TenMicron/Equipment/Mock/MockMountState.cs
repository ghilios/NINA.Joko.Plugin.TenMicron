#region "copyright"

/*
    Copyright © 2021 - 2021 George Hilios <ghilios+NINA@googlemail.com>

    This Source Code Form is subject to the terms of the Mozilla Public
    License, v. 2.0. If a copy of the MPL was not distributed with this
    file, You can obtain one at http://mozilla.org/MPL/2.0/.
*/

#endregion "copyright"

using System;

namespace NINA.Joko.Plugin.TenMicron.Equipment.Mock {

    /// <summary>
    /// What the mock mount remembers between connections, such as its alignment and saved models. It outlives the telescope device,
    /// which NINA recreates on every rescan.
    /// </summary>
    public class MockMountState {
        private readonly object stateLock = new object();
        private TenMicronCommandEmulator emulator;
        private (string ModelName, Version FirmwareVersion, int MaxModelPoints) identity;

        /// <summary>
        /// The emulator reading from the given simulator. The previous state is kept unless the identity of the mount has changed
        /// </summary>
        public TenMicronCommandEmulator GetEmulator(IMockMountSimulator simulator, string modelName, Version firmwareVersion, int maxModelPoints) {
            lock (stateLock) {
                var requested = (modelName, firmwareVersion, maxModelPoints);
                if (emulator == null || identity != requested) {
                    emulator = new TenMicronCommandEmulator(simulator, modelName, firmwareVersion, maxModelPoints);
                    identity = requested;
                } else {
                    emulator.AttachSimulator(simulator);
                }
                return emulator;
            }
        }
    }
}
