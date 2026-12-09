// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Ports;
using System.Linq;
using System.Threading;
using nanoFramework.Tools.Debugger;
using nanoFramework.Tools.Debugger.NFDevice;
using nanoFramework.Tools.FirmwareFlasher.Mcuboot;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// A device answering in MCUboot serial recovery.
    /// </summary>
    internal sealed class McubootRecoveryDevice
    {
        public McubootRecoveryDevice(string portName, string targetName, string bootloaderVersion = null)
        {
            PortName = portName;
            TargetName = targetName;
            BootloaderVersion = bootloaderVersion;
        }

        /// <summary>
        /// nanoMCUboot version it reports, <see langword="null"/> for bootloaders that don't report it.
        /// </summary>
        public string BootloaderVersion { get; }

        /// <summary>
        /// Serial port it answers at.
        /// </summary>
        public string PortName { get; }

        /// <summary>
        /// Target name it reports, <see langword="null"/> for bootloaders that don't report it.
        /// </summary>
        public string TargetName { get; }
    }

    /// <summary>
    /// A device running nanoCLR (or nanoBooter), reached over Wire Protocol.
    /// </summary>
    internal interface IMcubootRunningDevice : IDisposable
    {
        string TargetName { get; }

        bool HasMcuboot { get; }

        string ClrVersion { get; }

        /// <summary>
        /// nanoMCUboot version the device reports, <see langword="null"/> if it doesn't.
        /// </summary>
        string BooterVersion { get; }

        bool RebootToRecovery();
    }

    /// <summary>
    /// Access to the serial ports, replaceable in tests.
    /// </summary>
    internal interface IMcubootDeviceAccess
    {
        string[] GetPortNames();

        /// <returns><see langword="null"/> if nothing answers SMP at the port.</returns>
        McubootRecoveryDevice ProbeRecovery(string portName);

        /// <returns><see langword="null"/> if nothing answers Wire Protocol at the port.</returns>
        IMcubootRunningDevice ConnectRunning(string portName);
    }

    /// <summary>
    /// Finds MCUboot devices and follows them when they are switched to serial recovery.
    /// </summary>
    internal static class McubootRecovery
    {
        internal static bool IsMcubootDevice(IMcubootDeviceAccess access, string portName)
        {
            if (access.ProbeRecovery(portName) != null)
            {
                return true;
            }

            using IMcubootRunningDevice device = access.ConnectRunning(portName);

            return device?.HasMcuboot == true;
        }

        /// <summary>
        /// Waits for a device that was told to reboot into serial recovery to show up.
        /// </summary>
        /// <param name="access">Access to the serial ports.</param>
        /// <param name="originalPort">Port the device was at before rebooting.</param>
        /// <param name="portsBefore">Ports that existed before rebooting.</param>
        /// <param name="targetName">Target name reported by the device before rebooting.</param>
        /// <param name="timeout">How long to wait.</param>
        /// <param name="retryDelay">Pause between attempts.</param>
        /// <returns>
        /// The device, at its original port or at a port that appeared meanwhile, or <see langword="null"/>.
        /// A new port is only taken if it reports the same target; the original one also when it reports none.
        /// </returns>
        internal static McubootRecoveryDevice FindRecoveryDevice(
            IMcubootDeviceAccess access,
            string originalPort,
            IReadOnlyCollection<string> portsBefore,
            string targetName,
            TimeSpan timeout,
            TimeSpan retryDelay)
        {
            var stopwatch = Stopwatch.StartNew();

            do
            {
                McubootRecoveryDevice device = access.ProbeRecovery(originalPort);

                if (device != null
                    && (device.TargetName is null || IsSameTarget(device.TargetName, targetName)))
                {
                    return device;
                }

                foreach (string portName in access.GetPortNames().Except(portsBefore, StringComparer.OrdinalIgnoreCase))
                {
                    device = access.ProbeRecovery(portName);

                    if (device != null && IsSameTarget(device.TargetName, targetName))
                    {
                        return device;
                    }
                }

                Thread.Sleep(retryDelay);
            }
            while (stopwatch.Elapsed < timeout);

            return null;
        }

        internal static bool IsSameTarget(string first, string second) =>
            first != null && string.Equals(first, second, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Access to the actual serial ports.
    /// </summary>
    internal sealed class McubootDeviceAccess : IMcubootDeviceAccess
    {
        // other applications (e.g. the device watcher of an IDE) probe ports too, so wait for them
        private const int PortAccessTimeout = 10_000;

        public string[] GetPortNames() => SerialPort.GetPortNames();

        public McubootRecoveryDevice ProbeRecovery(string portName)
        {
            using var access = GlobalExclusiveDeviceAccess.TryGet(portName, PortAccessTimeout);

            if (access is null)
            {
                return null;
            }

            try
            {
                using var client = new McumgrClient(
                    portName,
                    McubootDeviceDiscovery.DefaultBaudRate,
                    McubootDeviceDiscovery.DefaultProbeTimeoutMs,
                    verbosity: VerbosityLevel.Quiet);

                client.Open();

                _ = client.GetParametersAsync().GetAwaiter().GetResult();

                string targetName = null;
                string bootloaderVersion = null;

                try
                {
                    client.TimeoutMs = McubootDeviceDiscovery.DefaultDetailsTimeoutMs;

                    McumgrDeviceInfo deviceInfo = client.GetDeviceInfoAsync().GetAwaiter().GetResult();

                    targetName = deviceInfo.TargetName;
                    bootloaderVersion = deviceInfo.NanoMcubootVersion;
                }
                catch (Exception ex) when (ex is McumgrTimeoutException or McumgrProtocolException)
                {
                    // older bootloaders don't report it
                }

                return new McubootRecoveryDevice(
                    portName,
                    string.IsNullOrEmpty(targetName) ? null : targetName,
                    string.IsNullOrEmpty(bootloaderVersion) ? null : bootloaderVersion);
            }
            catch (Exception ex) when (ex is McumgrTimeoutException
                                       or McumgrProtocolException
                                       or UnauthorizedAccessException
                                       or IOException
                                       or ArgumentException
                                       or InvalidOperationException
                                       or TimeoutException)
            {
                // not in serial recovery, port busy or not there (yet)
                return null;
            }
        }

        public IMcubootRunningDevice ConnectRunning(string portName)
        {
            try
            {
                PortBase port = PortBase.CreateInstanceForSerial(false);
                NanoDeviceOperations.DisableMcubootSmpProbe(port);

                NanoDeviceBase device = NanoDeviceOperations.AddDevice(port, portName);

                if (device is null)
                {
                    return null;
                }

                if (device.DebugEngine is null)
                {
                    device.CreateDebugEngine();
                }

                if (!device.DebugEngine.Connect(false, true))
                {
                    device.Disconnect(true);

                    return null;
                }

                return new RunningDevice(device);
            }
            catch (Exception ex)
            {
                NanoTelemetry.TrackException(ex, "mcubootConnect");

                return null;
            }
        }

        private sealed class RunningDevice : IMcubootRunningDevice
        {
            private readonly NanoDeviceBase _device;
            private bool _disposed;

            public RunningDevice(NanoDeviceBase device)
            {
                _device = device;

                if (device.DebugEngine.IsConnectedTonanoCLR)
                {
                    try
                    {
                        ClrVersion = device.GetDeviceInfo(true)?.ClrBuildVersion?.ToString();
                    }
                    catch (Exception ex)
                    {
                        // only used to skip an update that isn't needed
                        NanoTelemetry.TrackException(ex, "mcubootDeviceInfo");
                    }
                }
            }

            public string TargetName => _device.TargetName;

            public bool HasMcuboot => _device.HasMCUboot;

            public string ClrVersion { get; }

            public string BooterVersion => NanoDeviceOperations.GetBooterVersion(_device);

            public bool RebootToRecovery() => _device.RebootDevice(RebootOptions.EnterMcubootSerial);

            public void Dispose()
            {
                if (!_disposed)
                {
                    _disposed = true;
                    _device.Disconnect(true);
                }
            }
        }
    }
}
