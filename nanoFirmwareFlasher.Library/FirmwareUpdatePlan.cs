// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// How the device is reached for an update. It decides which images can be updated.
    /// </summary>
    internal enum UpdateChannel
    {
        /// <summary>
        /// Serial port (Wire Protocol or SMP): the nanoCLR only.
        /// </summary>
        Serial,

        /// <summary>
        /// JTAG, SWD or DFU: the bootloader and then the nanoCLR.
        /// </summary>
        Probe,
    }

    /// <summary>
    /// Version handling shared by the update flows.
    /// </summary>
    internal static class FirmwareVersions
    {
        // 2.0.2-preview.7 and 1.0.0+31 are what the devices report as 2.0.2.7 and 1.0.0.31
        private static readonly Regex s_separators = new(@"^(\d+\.\d+\.\d+)(?:-preview\.|\+|\.)(\d+)$", RegexOptions.Compiled | RegexOptions.IgnoreCase);

        /// <summary>
        /// Gets the <see cref="Version"/> a package version stands for, in the form devices report it.
        /// </summary>
        /// <returns><see langword="null"/> if it doesn't have a usable form.</returns>
        internal static Version Normalize(string version)
        {
            if (string.IsNullOrWhiteSpace(version))
            {
                return null;
            }

            version = version.Trim();

            Match match = s_separators.Match(version);

            if (match.Success)
            {
                version = $"{match.Groups[1].Value}.{match.Groups[2].Value}";
            }

            return Version.TryParse(version, out Version result) ? result : null;
        }

        /// <summary>
        /// Decides if an image has to be flashed.
        /// </summary>
        /// <param name="deviceVersion">Version the device reports. <see langword="null"/> or empty when it can't be read, or there is no image.</param>
        /// <param name="packageVersion">Version of the package.</param>
        /// <param name="manifestVersion">The version inside the package, for packages that carry it. It wins over <paramref name="packageVersion"/>:
        /// v1 preview packages were versioned after the firmware, not after the CLR inside.</param>
        /// <param name="explicitRequest">The user asked for this version, or to force it.</param>
        /// <returns><see langword="true"/> to flash.</returns>
        internal static bool ShouldUpdate(
            string deviceVersion,
            string packageVersion,
            string manifestVersion,
            bool explicitRequest)
        {
            Version candidate = Normalize(manifestVersion) ?? Normalize(packageVersion);

            // nothing to compare with: install, as before
            if (candidate is null)
            {
                return true;
            }

            Version device = Normalize(deviceVersion);

            if (device is null || device == new Version(0, 0, 0, 0))
            {
                return true;
            }

            return explicitRequest ? candidate != device : candidate > device;
        }

        /// <summary>
        /// Gets the version a package is compared by: the nanoCLR version of the manifest, else the package version.
        /// </summary>
        internal static Version GetCandidateVersion(string packageVersion, string manifestVersion) => Normalize(manifestVersion) ?? Normalize(packageVersion);

        /// <summary>
        /// Checks whether the device runs a nanoCLR newer than the package, using the same version <see cref="ShouldUpdate"/> compares.
        /// </summary>
        internal static bool IsDeviceNewer(string deviceVersion, string packageVersion, string manifestVersion)
        {
            Version candidate = GetCandidateVersion(packageVersion, manifestVersion);
            Version device = Normalize(deviceVersion);

            return candidate is not null && device is not null && device > candidate;
        }

        /// <summary>
        /// Checks a bootloader version against the lowest one a nanoCLR works with.
        /// </summary>
        /// <returns><see langword="true"/> if the bootloader is known to be older.</returns>
        internal static bool IsOlderThan(string bootloaderVersion, string minVersion)
        {
            Version min = Normalize(minVersion);
            Version actual = Normalize(bootloaderVersion);

            return min is not null && actual is not null && actual < min;
        }
    }

    /// <summary>
    /// What an update of a device with a nanoCLR package has to do.
    /// </summary>
    internal sealed class FirmwareUpdatePlan
    {
        /// <summary>
        /// The package has no bootloader details: one combined package per target, handled as before.
        /// </summary>
        public bool IsLegacyPackage { get; private set; }

        /// <summary>
        /// Flash the bootloader.
        /// </summary>
        public bool UpdateBootloader { get; private set; }

        /// <summary>
        /// The bootloader kind to flash.
        /// </summary>
        public BootloaderKind BootloaderKind { get; private set; }

        /// <summary>
        /// Version of the bootloader package to use. <see langword="null"/> or <c>latest</c> for the latest one.
        /// </summary>
        public string BootloaderVersion { get; private set; }

        /// <summary>
        /// The nanoBooter in the nanoCLR package is the one to flash, there's no need for the nanoBooter package.
        /// </summary>
        public bool BootloaderFromClrPackage { get; private set; }

        /// <summary>
        /// <see cref="ExitCodes.OK"/>, or why the update isn't done.
        /// </summary>
        public ExitCodes Result { get; private set; } = ExitCodes.OK;

        /// <summary>
        /// Explains <see cref="Result"/> when it isn't OK.
        /// </summary>
        public string Refusal { get; private set; }

        /// <summary>
        /// Images that aren't updated, and why, to tell the user.
        /// </summary>
        public List<string> Skipped { get; } = [];

        /// <summary>
        /// Name of the package that carries the bootloader image.
        /// </summary>
        public static string GetBootloaderPackageName(string target, BootloaderKind kind) =>
            kind == BootloaderKind.NanoMcuboot ? $"{target}-nanoMCUboot" : $"{target}-nanoBooter";

        /// <summary>
        /// Works out what to update.
        /// </summary>
        /// <param name="manifest">Metadata of the nanoCLR package. <see langword="null"/> if it has none.</param>
        /// <param name="channel">How the device is reached.</param>
        /// <param name="deviceBootloader">The kind of bootloader the device has, <see cref="BootloaderKind.Unknown"/> if not known (probe).</param>
        /// <param name="deviceBootloaderVersion">The bootloader version the device reports, <see langword="null"/> if it can't be read.</param>
        /// <param name="requestedBootloaderVersion">What the user asked for as bootloader version: <c>latest</c> or a version. <see langword="null"/> for the one the CLR was built with.</param>
        public static FirmwareUpdatePlan Create(
            FirmwareManifest manifest,
            UpdateChannel channel,
            BootloaderKind deviceBootloader,
            string deviceBootloaderVersion,
            string requestedBootloaderVersion)
        {
            var plan = new FirmwareUpdatePlan();

            if (manifest is null || !manifest.IsPerImagePackage)
            {
                // v1: the package has it all
                plan.IsLegacyPackage = true;
                plan.UpdateBootloader = channel == UpdateChannel.Probe;

                return plan;
            }

            BootloaderInfo bootloader = manifest.Bootloader;
            plan.BootloaderKind = bootloader.Kind;

            if (bootloader.Kind is BootloaderKind.None or BootloaderKind.Unknown)
            {
                return plan;
            }

            string bootloaderName = bootloader.Kind == BootloaderKind.NanoMcuboot ? "nanoMCUboot" : "nanoBooter";

            // a device and a package for different bootloaders: no CLR image works on both
            bool mismatch = deviceBootloader is BootloaderKind.NanoBooter or BootloaderKind.NanoMcuboot
                && deviceBootloader != bootloader.Kind;

            if (channel == UpdateChannel.Serial)
            {
                if (mismatch)
                {
                    plan.Result = ExitCodes.E10035;
                    plan.Refusal = $"This firmware needs {bootloaderName}, but the device has {(deviceBootloader == BootloaderKind.NanoMcuboot ? "nanoMCUboot" : "nanoBooter")}. A one time update through JTAG/SWD or DFU is required, it can't be done over the serial port.";

                    return plan;
                }

                if (FirmwareVersions.IsOlderThan(deviceBootloaderVersion, bootloader.MinVersion))
                {
                    plan.Result = ExitCodes.E10034;
                    plan.Refusal = $"This firmware needs {bootloaderName} {bootloader.MinVersion} or newer, the device has {deviceBootloaderVersion}. Update the bootloader through JTAG/SWD or DFU first, it can't be done over the serial port.";

                    return plan;
                }

                plan.Skipped.Add($"{bootloaderName}: not updated over a serial port, only nanoCLR is");

                return plan;
            }

            // probe: bootloader first
            bool latest = string.Equals(requestedBootloaderVersion, "latest", StringComparison.OrdinalIgnoreCase);
            bool explicitVersion = !string.IsNullOrEmpty(requestedBootloaderVersion) && !latest;

            string version = explicitVersion
                ? requestedBootloaderVersion
                : latest ? "latest" : bootloader.Version;

            // the nanoCLR package can't say which one is the latest
            if (explicitVersion && FirmwareVersions.IsOlderThan(requestedBootloaderVersion, bootloader.MinVersion))
            {
                plan.Result = ExitCodes.E10034;
                plan.Refusal = $"{bootloaderName} {requestedBootloaderVersion} is older than {bootloader.MinVersion}, the oldest one this firmware works with.";

                return plan;
            }

            plan.BootloaderVersion = version;

            // the booter built with the CLR is in its package, nanoMCUboot only ever comes in its own
            plan.BootloaderFromClrPackage = bootloader.Kind == BootloaderKind.NanoBooter && !explicitVersion && !latest;

            bool alreadyThere = !mismatch
                && !explicitVersion
                && !latest
                && !string.IsNullOrEmpty(deviceBootloaderVersion)
                && !string.IsNullOrEmpty(bootloader.Version)
                && FirmwareVersions.Normalize(deviceBootloaderVersion) == FirmwareVersions.Normalize(bootloader.Version);

            if (alreadyThere)
            {
                plan.Skipped.Add($"{bootloaderName} {deviceBootloaderVersion}: device already has it");
            }
            else
            {
                plan.UpdateBootloader = true;
            }

            return plan;
        }
    }
}
