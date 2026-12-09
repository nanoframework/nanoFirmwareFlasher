// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace nanoFramework.Tools.FirmwareFlasher
{
    /// <summary>
    /// Runs STM32 specific operations.
    /// </summary>
    public class Stm32Operations
    {
        /// <summary>
        /// Updates the device firmware.
        /// </summary>
        /// <param name="targetName">The name of the target.</param>
        /// <param name="fwVersion">The firmware version to send.</param>
        /// <param name="preview">Whether preview packages should be used.</param>
        /// <param name="archiveDirectoryPath">Path to the archive directory where all targets are located. Pass <c>null</c> if there is no archive.
        /// If not <c>null</c>, the package will always be retrieved from the archive and never be downloaded.</param>
        /// <param name="updateFw">Update firmware to latest version.</param>
        /// <param name="applicationPath">Path to the directory where the files are located.</param>
        /// <param name="deploymentAddress">The start memory address.</param>
        /// <param name="dfuDeviceId">The DFU device ID.</param>
        /// <param name="jtagId">The JTAG ID.</param>
        /// <param name="serialPort">Serial port for UART bootloader connection (e.g. COM3).</param>
        /// <param name="fitCheck">Checks whether the firmware will fit.</param>
        /// <param name="updateInterface">The connection interface.</param>
        /// <param name="verbosity">The verbosity level to use.</param>
        /// <param name="verify">Whether to verify the flash after programming when supported by the selected transport.</param>
        /// <param name="booterVersion">Version of the bootloader package (nanoBooter or nanoMCUboot) to flash, or <c>latest</c>.
        /// <see langword="null"/> for the bootloader the nanoCLR package was built with. Only used with firmware packages that ship the bootloader apart.</param>
        /// <returns>The outcome.</returns>
        public static async System.Threading.Tasks.Task<ExitCodes> UpdateFirmwareAsync(
            string targetName,
            string fwVersion,
            bool preview,
            string archiveDirectoryPath,
            bool updateFw,
            string applicationPath,
            string deploymentAddress,
            string dfuDeviceId,
            string jtagId,
            string serialPort,
            bool fitCheck,
            Interface updateInterface,
            VerbosityLevel verbosity,
            bool verify = false,
            string booterVersion = null)
        {
            bool isApplicationBinFile = false;

            // if a target name wasn't specified use the default (and only available) ESP32 target
            if (string.IsNullOrEmpty(targetName))
            {
                return ExitCodes.E1000;
            }

            Stm32Firmware firmware = new Stm32Firmware(
                targetName,
                fwVersion,
                preview)
            {
                Verbosity = verbosity
            };

            // need to download update package?
            if (updateFw)
            {
                ExitCodes operationResult = await firmware.DownloadAndExtractAsync(archiveDirectoryPath);
                if (operationResult != ExitCodes.OK)
                {
                    return operationResult;
                }
                // download successful
            }

            // setup files to flash
            var filesToFlash = new List<string>();

            // where the bootloader starts, to run it after flashing
            object booterStartAddress = firmware.BooterStartAddress;

            if (updateFw)
            {
                // a serial port can't tell a bootloader apart from here: through a probe or DFU the bootloader is flashed
                FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(
                    firmware.Manifest,
                    UpdateChannel.Probe,
                    BootloaderKind.Unknown,
                    null,
                    booterVersion);

                if (plan.Result != ExitCodes.OK)
                {
                    ReportRefusal(plan, verbosity);

                    return plan.Result;
                }

                if (plan.IsLegacyPackage)
                {
                    filesToFlash.Add(firmware.NanoBooterFile);
                    filesToFlash.Add(firmware.NanoClrFile);
                }
                else
                {
                    // the images of a package without a bootloader: nanoCLR only
                    string bootloaderFile = null;
                    string bootloaderLabel = null;

                    if (plan.UpdateBootloader && plan.BootloaderKind is BootloaderKind.NanoBooter or BootloaderKind.NanoMcuboot)
                    {
                        string imageName = plan.BootloaderKind == BootloaderKind.NanoMcuboot ? "nanoMCUboot" : "nanoBooter";

                        if (plan.BootloaderFromClrPackage && firmware.NanoBooterFile is not null)
                        {
                            bootloaderFile = firmware.NanoBooterFile;
                            bootloaderLabel = $"{imageName} {firmware.Manifest.Bootloader.Version}";
                        }
                        else
                        {
                            var bootloader = new BootloaderFirmware(targetName, plan.BootloaderKind, plan.BootloaderVersion, preview)
                            {
                                Verbosity = verbosity
                            };

                            ExitCodes bootloaderResult = await bootloader.DownloadBootloaderAsync(archiveDirectoryPath);

                            if (bootloaderResult != ExitCodes.OK)
                            {
                                return bootloaderResult;
                            }

                            // "latest" is only known now
                            if (FirmwareVersions.IsOlderThan(bootloader.Version, firmware.Manifest.Bootloader.MinVersion))
                            {
                                OutputWriter.ForegroundColor = ConsoleColor.Red;
                                OutputWriter.WriteLine($"{plan.BootloaderKind} {bootloader.Version} is older than {firmware.Manifest.Bootloader.MinVersion}, the oldest one this firmware works with.");
                                OutputWriter.ForegroundColor = ConsoleColor.White;

                                return ExitCodes.E10034;
                            }

                            bootloaderFile = bootloader.BootloaderHexFile;
                            booterStartAddress = bootloader.BootloaderStartAddress;
                            bootloaderLabel = $"{imageName} {bootloader.Version}";
                        }
                    }

                    if (firmware.NanoClrFile is null)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Red;
                        OutputWriter.WriteLine("The firmware package doesn't have nanoCLR.hex.");
                        OutputWriter.ForegroundColor = ConsoleColor.White;

                        return ExitCodes.E9007;
                    }

                    if (bootloaderFile is not null)
                    {
                        filesToFlash.Add(bootloaderFile);
                    }

                    filesToFlash.Add(firmware.NanoClrFile);

                    ReportImages(
                        bootloaderLabel,
                        $"nanoCLR {firmware.Manifest.NanoClrVersion ?? firmware.Version}",
                        plan,
                        verbosity);
                }
            }

            // need to include application file?
            if (!string.IsNullOrEmpty(applicationPath))
            {
                // check application file
                if (File.Exists(applicationPath))
                {
                    // check if application is BIN or HEX file
                    if (Path.GetExtension(applicationPath) == "hex")
                    {
                        // HEX we are good with adding it to the flash package
                        filesToFlash.Add(new FileInfo(applicationPath).FullName);
                    }
                    else
                    {
                        // BIN app, set flag
                        isApplicationBinFile = true;
                    }
                }
                else
                {
                    return ExitCodes.E9008;
                }
            }

            if (updateInterface == Interface.NativeDfu
                || updateInterface == Interface.NativeSwd
                || updateInterface == Interface.NativeStLink)
            {
                // A native transport was requested explicitly — nothing to resolve.
            }
            else if (updateInterface == Interface.Jtag)
            {
                // --jtag: use a native ST-LINK probe, falling back to native CMSIS-DAP SWD.
                bool nativeFound = false;

                try
                {
                    if (StmStLinkDevice.ListDevices().Count > 0)
                    {
                        if (verbosity >= VerbosityLevel.Detailed)
                        {
                            OutputWriter.ForegroundColor = ConsoleColor.Cyan;
                            OutputWriter.WriteLine("Found ST-LINK probe — using native ST-LINK transport.");
                            OutputWriter.ForegroundColor = ConsoleColor.White;
                        }

                        updateInterface = Interface.NativeStLink;
                        nativeFound = true;
                    }
                }
                catch
                {
                    // Native ST-LINK enumeration not available
                }

                if (!nativeFound)
                {
                    try
                    {
                        if (StmSwdDevice.ListDevices().Count > 0)
                        {
                            if (verbosity >= VerbosityLevel.Detailed)
                            {
                                OutputWriter.ForegroundColor = ConsoleColor.Cyan;
                                OutputWriter.WriteLine("Found CMSIS-DAP probe — using native SWD transport.");
                                OutputWriter.ForegroundColor = ConsoleColor.White;
                            }

                            updateInterface = Interface.NativeSwd;
                            nativeFound = true;
                        }
                    }
                    catch
                    {
                        // Native SWD enumeration not available
                    }
                }

                if (!nativeFound)
                {
                    // no JTAG/SWD probe was found
                    return ExitCodes.E5001;
                }
            }
            else if (updateInterface == Interface.Dfu)
            {
                // --dfu: use a native USB DFU device.
                bool nativeFound = false;

                try
                {
                    if (StmNativeDfuDevice.ListDevices().Count > 0)
                    {
                        if (verbosity >= VerbosityLevel.Detailed)
                        {
                            OutputWriter.ForegroundColor = ConsoleColor.Cyan;
                            OutputWriter.WriteLine("Found DFU device — using native USB DFU.");
                            OutputWriter.ForegroundColor = ConsoleColor.White;
                        }

                        updateInterface = Interface.NativeDfu;
                        nativeFound = true;
                    }
                }
                catch
                {
                    // Native DFU enumeration not available
                }

                if (!nativeFound)
                {
                    // no DFU device was found
                    return ExitCodes.E1000;
                }
            }
            else if (updateInterface == Interface.None)
            {
                // Auto-detect the best available native transport.
                // An explicitly supplied device id implies the transport the user wants.
                if (dfuDeviceId != null)
                {
                    updateInterface = Interface.NativeDfu;
                }
                else if (jtagId != null)
                {
                    updateInterface = Interface.NativeStLink;
                }
                else
                {
                    updateInterface = DetectNativeInterface();

                    if (verbosity >= VerbosityLevel.Detailed)
                    {
                        string label = updateInterface switch
                        {
                            Interface.NativeStLink => "ST-LINK probe — using native transport.",
                            Interface.NativeSwd => "CMSIS-DAP probe — using native SWD transport.",
                            Interface.NativeDfu => "DFU device — using native USB DFU.",
                            _ => null,
                        };

                        if (label != null)
                        {
                            OutputWriter.ForegroundColor = ConsoleColor.Cyan;
                            OutputWriter.WriteLine($"Auto-detected {label}");
                            OutputWriter.ForegroundColor = ConsoleColor.White;
                        }
                    }
                }
            }

            if (updateInterface != Interface.NativeDfu
                && updateInterface != Interface.NativeSwd
                && updateInterface != Interface.NativeStLink)
            {
                // no device was found
                return ExitCodes.E9010;
            }

            // update using DFU
            if (updateInterface == Interface.NativeDfu)
            {
                // Native USB DFU update — no external tools required (Windows only)

                try
                {
                    using StmNativeDfuDevice nativeDfuDevice = new StmNativeDfuDevice(dfuDeviceId);

                    if (!nativeDfuDevice.DevicePresent)
                    {
                        return ExitCodes.E1000;
                    }

                    if (verbosity >= VerbosityLevel.Normal)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Cyan;

                        OutputWriter.WriteLine($"Connected to DFU device with ID {nativeDfuDevice.DfuId}");
                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine($"{nativeDfuDevice}");
                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    if (fitCheck)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Yellow;

                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine("It's not possible to perform image fit check for devices connected with DFU");
                        OutputWriter.WriteLine("");

                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    ExitCodes operationResult = ExitCodes.OK;

                    // set verbosity
                    nativeDfuDevice.Verbosity = verbosity;

                    // Native DFU requires mass erase before firmware update.
                    nativeDfuDevice.DoMassErase = updateFw;

                    // write HEX files to flash
                    if (filesToFlash.Any(f => f.EndsWith(".hex")))
                    {
                        operationResult = nativeDfuDevice.FlashHexFiles(filesToFlash);
                    }

                    if (operationResult == ExitCodes.OK && isApplicationBinFile)
                    {
                        operationResult = nativeDfuDevice.FlashBinFiles([applicationPath], [deploymentAddress]);
                    }

                    if (updateFw
                        && operationResult == ExitCodes.OK)
                    {
                        // start execution on MCU from bootloader address
                        nativeDfuDevice.StartExecution($"{booterStartAddress:X8}");
                    }

                    return operationResult;
                }
                catch (CantConnectToDfuDeviceException)
                {
                    return ExitCodes.E1005;
                }
                catch (Exception ex)
                {
                    NanoTelemetry.TrackException(ex, "stm32NativeDfu");

                    return ExitCodes.E5031;
                }
            }
            else if (updateInterface == Interface.NativeSwd)
            {
                // Native SWD via CMSIS-DAP — no external tools required

                try
                {
                    using StmSwdDevice swdDevice = new StmSwdDevice(jtagId);

                    if (!swdDevice.DevicePresent)
                    {
                        return ExitCodes.E5001;
                    }

                    if (verbosity >= VerbosityLevel.Normal)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Cyan;

                        OutputWriter.WriteLine($"Connected to target via CMSIS-DAP probe {swdDevice.ProbeId}");
                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine($"{swdDevice}");
                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    if (fitCheck)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Yellow;

                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine("Image fit check is not supported for native SWD connections.");
                        OutputWriter.WriteLine("");

                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    ExitCodes operationResult = ExitCodes.OK;

                    // set verbosity
                    swdDevice.Verbosity = verbosity;

                    // mass erase when performing firmware update
                    swdDevice.DoMassErase = updateFw;

                    swdDevice.Verify = verify;

                    // write HEX files to flash
                    if (filesToFlash.Any(f => f.EndsWith(".hex")))
                    {
                        operationResult = swdDevice.FlashHexFiles(filesToFlash);
                    }

                    if (operationResult == ExitCodes.OK && isApplicationBinFile)
                    {
                        operationResult = swdDevice.FlashBinFiles([applicationPath], [deploymentAddress]);
                    }

                    if (operationResult == ExitCodes.OK)
                    {
                        // reset MCU so it starts running the flashed firmware
                        swdDevice.ResetMcu();
                    }

                    return operationResult;
                }
                catch (CantConnectToJtagDeviceException ex)
                {
                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine($"SWD probe connection failed: {ex.Message}");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                    return ExitCodes.E5002;
                }
                catch (Exception ex)
                {
                    NanoTelemetry.TrackException(ex, "stm32NativeSwd");

                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine($"Unexpected SWD probe error: {ex.Message}");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                    return ExitCodes.E5041;
                }
            }
            else if (updateInterface == Interface.NativeStLink)
            {
                // Native SWD via ST-LINK V2/V3 — no external tools required

                try
                {
                    using StmStLinkDevice stLinkDevice = new StmStLinkDevice(jtagId);

                    if (!stLinkDevice.DevicePresent)
                    {
                        return ExitCodes.E5001;
                    }

                    if (verbosity >= VerbosityLevel.Normal)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Cyan;

                        OutputWriter.WriteLine($"Connected to target via ST-LINK probe {stLinkDevice.ProbeId}");
                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine($"{stLinkDevice}");
                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    if (fitCheck)
                    {
                        OutputWriter.ForegroundColor = ConsoleColor.Yellow;

                        OutputWriter.WriteLine("");
                        OutputWriter.WriteLine("Image fit check is not supported for native ST-LINK connections.");
                        OutputWriter.WriteLine("");

                        OutputWriter.ForegroundColor = ConsoleColor.White;
                    }

                    ExitCodes operationResult = ExitCodes.OK;

                    // set verbosity
                    stLinkDevice.Verbosity = verbosity;

                    // mass erase when performing firmware update
                    stLinkDevice.DoMassErase = updateFw;

                    stLinkDevice.Verify = verify;

                    // write HEX files to flash
                    if (filesToFlash.Any(f => f.EndsWith(".hex")))
                    {
                        operationResult = stLinkDevice.FlashHexFiles(filesToFlash);
                    }

                    if (operationResult == ExitCodes.OK && isApplicationBinFile)
                    {
                        operationResult = stLinkDevice.FlashBinFiles([applicationPath], [deploymentAddress]);
                    }

                    if (operationResult == ExitCodes.OK)
                    {
                        // reset MCU so it starts running the flashed firmware
                        stLinkDevice.ResetMcu();
                    }

                    return operationResult;
                }
                catch (CantConnectToJtagDeviceException ex)
                {
                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine($"ST-LINK connection failed: {ex.Message}");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                    return ExitCodes.E5002;
                }
                catch (Exception ex)
                {
                    NanoTelemetry.TrackException(ex, "stm32NativeStLink");

                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine($"Unexpected ST-LINK error: {ex.Message}");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                    return ExitCodes.E5041;
                }
            }

            // A native transport is guaranteed at this point (validated above);
            // this is a defensive fallback so all code paths return a value.
            return ExitCodes.E9010;
        }

        private static void ReportRefusal(FirmwareUpdatePlan plan, VerbosityLevel verbosity)
        {
            if (verbosity > VerbosityLevel.Quiet)
            {
                OutputWriter.ForegroundColor = ConsoleColor.Red;
                OutputWriter.WriteLine(plan.Refusal);
                OutputWriter.ForegroundColor = ConsoleColor.White;
            }
        }

        // tells which image is flashed with which version, and which isn't
        private static void ReportImages(string bootloader, string clr, FirmwareUpdatePlan plan, VerbosityLevel verbosity)
        {
            if (verbosity < VerbosityLevel.Normal)
            {
                return;
            }

            OutputWriter.ForegroundColor = ConsoleColor.Yellow;

            if (bootloader is not null)
            {
                OutputWriter.WriteLine($"Flashing {bootloader}");
            }

            OutputWriter.WriteLine($"Flashing {clr}");

            foreach (string skipped in plan.Skipped)
            {
                OutputWriter.WriteLine($"Skipped {skipped}");
            }

            OutputWriter.ForegroundColor = ConsoleColor.White;
        }

        /// <summary>
        /// Resets the device.
        /// </summary>
        /// <param name="jtagId">the JTAG ID.</param>
        /// <param name="verbosity">The verbosity level.</param>
        /// <returns>The outcome.</returns>
        public static ExitCodes ResetMcu(
            string jtagId,
            VerbosityLevel verbosity)
        {
            // Try native ST-LINK first
            try
            {
                var stLinkProbes = StmStLinkDevice.ListDevices();

                if (stLinkProbes.Count > 0)
                {
                    using StmStLinkDevice stLinkDevice = new StmStLinkDevice(jtagId);

                    if (stLinkDevice.DevicePresent)
                    {
                        if (verbosity >= VerbosityLevel.Normal)
                        {
                            OutputWriter.WriteLine($"Connected to target via ST-LINK probe {stLinkDevice.ProbeId}");
                        }

                        stLinkDevice.Verbosity = verbosity;
                        return stLinkDevice.ResetMcu();
                    }
                }
            }
            catch
            {
                // Native ST-LINK enumeration not available
            }

            // Try native CMSIS-DAP
            try
            {
                var swdProbes = StmSwdDevice.ListDevices();

                if (swdProbes.Count > 0)
                {
                    using StmSwdDevice swdDevice = new StmSwdDevice(jtagId);

                    if (swdDevice.DevicePresent)
                    {
                        if (verbosity >= VerbosityLevel.Normal)
                        {
                            OutputWriter.WriteLine($"Connected to target via CMSIS-DAP probe {swdDevice.ProbeId}");
                        }

                        swdDevice.Verbosity = verbosity;
                        return swdDevice.ResetMcu();
                    }
                }
            }
            catch
            {
                // Native SWD enumeration not available
            }

            // no native ST-LINK or CMSIS-DAP probe found
            return ExitCodes.E5001;
        }

        /// <summary>
        /// Erases the device flash memory.
        /// </summary>
        /// <param name="jtagId">The ID of the JTAG interface.</param>
        /// <param name="verbosity">The verbosity level.</param>
        /// <returns>The outcome.</returns>
        public static ExitCodes MassErase(
            string jtagId,
            VerbosityLevel verbosity)
        {
            // Try native ST-LINK first
            try
            {
                var stLinkProbes = StmStLinkDevice.ListDevices();

                if (stLinkProbes.Count > 0)
                {
                    using StmStLinkDevice stLinkDevice = new StmStLinkDevice(jtagId);

                    if (stLinkDevice.DevicePresent)
                    {
                        if (verbosity >= VerbosityLevel.Normal)
                        {
                            OutputWriter.WriteLine($"Connected to target via ST-LINK probe {stLinkDevice.ProbeId}");
                        }

                        stLinkDevice.Verbosity = verbosity;
                        return stLinkDevice.MassErase();
                    }
                }
            }
            catch
            {
                // Native ST-LINK enumeration not available
            }

            // Try native CMSIS-DAP
            try
            {
                var swdProbes = StmSwdDevice.ListDevices();

                if (swdProbes.Count > 0)
                {
                    using StmSwdDevice swdDevice = new StmSwdDevice(jtagId);

                    if (swdDevice.DevicePresent)
                    {
                        if (verbosity >= VerbosityLevel.Normal)
                        {
                            OutputWriter.WriteLine($"Connected to target via CMSIS-DAP probe {swdDevice.ProbeId}");
                        }

                        swdDevice.Verbosity = verbosity;
                        return swdDevice.MassErase();
                    }
                }
            }
            catch
            {
                // Native SWD enumeration not available
            }

            // Try native DFU
            try
            {
                var nativeDfuDevices = StmNativeDfuDevice.ListDevices();

                if (nativeDfuDevices.Count > 0)
                {
                    using StmNativeDfuDevice dfuDevice = new StmNativeDfuDevice(jtagId);

                    if (dfuDevice.DevicePresent)
                    {
                        if (verbosity >= VerbosityLevel.Normal)
                        {
                            OutputWriter.WriteLine($"Connected to DFU device — using native USB DFU for mass erase");
                        }

                        dfuDevice.Verbosity = verbosity;
                        return dfuDevice.MassErase();
                    }
                }
            }
            catch
            {
                // Native DFU enumeration not available
            }

            // no native ST-LINK, CMSIS-DAP or DFU device found
            return ExitCodes.E5001;
        }

        /// <summary>
        /// Installs the JTAG drivers.
        /// </summary>
        /// <param name="verbosityLevel">Message verbosity level.</param>
        /// <returns>Installation result.</returns>
        /// <exception cref="Exception">The installation failed. Use verbose output to see why.</exception>
        public static ExitCodes InstallJtagDrivers(VerbosityLevel verbosityLevel)
        {
            if (RuntimeInformation.IsOSPlatform(OSPlatform.OSX))
            {
                OutputWriter.WriteLine("No driver installation needed on MacOS");
                return ExitCodes.OK;
            }
            else if (RuntimeInformation.IsOSPlatform(OSPlatform.Linux))
            {
                OutputWriter.ForegroundColor = ConsoleColor.Yellow;
                OutputWriter.WriteLine("Driver installation for JTAG no supported on Linux. Please refer to the STM32 website to get the specific drivers.");
                return ExitCodes.OK;
            }

            OutputWriter.ForegroundColor = ConsoleColor.Cyan;

            if (verbosityLevel >= VerbosityLevel.Normal)
            {
                OutputWriter.ForegroundColor = ConsoleColor.Cyan;
                OutputWriter.Write("Calling installer for STM32 JTAG drivers...");
                OutputWriter.ForegroundColor = ConsoleColor.White;
            }

            try
            {
                string installerPath;

                if (Environment.Is64BitOperatingSystem)
                {
                    installerPath = Path.Combine(Utilities.ExecutingPath, "stlink\\stsw-link009_v3\\dpinst_amd64.exe");
                }
                else
                {
                    installerPath = Path.Combine(Utilities.ExecutingPath, "stlink\\stsw-link009_v3\\dpinst_x86.exe");
                }

                if (!File.Exists(installerPath))
                {
                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine("");
                    OutputWriter.WriteLine("JTAG driver files not found. The STM32 CLI tools may have been excluded from the package.");
                    OutputWriter.WriteLine("Native transports (--nativestlink, --nativeswd) work without driver installation.");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                    return ExitCodes.E5000;
                }

                Process installerCli = new Process
                {
                    StartInfo = new ProcessStartInfo(installerPath)
                    {
                        WorkingDirectory = Path.Combine(Utilities.ExecutingPath, "stlink\\stsw-link009_v3"),
                        UseShellExecute = true
                    }
                };

                // execution command and...
                installerCli.Start();

                // ... wait for exit
                installerCli.WaitForExit();

                if (verbosityLevel >= VerbosityLevel.Normal)
                {
                    OutputWriter.ForegroundColor = ConsoleColor.Green;
                    OutputWriter.WriteLine("OK");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                }

                // always true as the drivers will be installed depending on user answering yes to elevate prompt
                // any errors or exceptions will be presented by the installer
                return ExitCodes.OK;
            }
            catch (Exception ex)
            {
                if (verbosityLevel >= VerbosityLevel.Normal)
                {
                    OutputWriter.ForegroundColor = ConsoleColor.Red;
                    OutputWriter.WriteLine("ERROR");
                    OutputWriter.ForegroundColor = ConsoleColor.White;
                }

                throw new Exception(ex.Message);
            }
        }

        /// <summary>
        /// Auto-detects which native transport (ST-LINK, CMSIS-DAP/SWD, or USB DFU) has
        /// a device connected, trying each in order and ignoring enumeration failures
        /// (a transport may simply be unavailable on this platform). This is the single
        /// source of truth for the auto-detect probe order, shared by direct bin/hex
        /// file flashing (the Tool project's Stm32Manager) and target-based firmware
        /// updates (<see cref="UpdateFirmwareAsync"/>), so the two entry points can't drift.
        /// </summary>
        /// <returns>
        /// The first available native <see cref="Interface"/>, tried in ST-LINK,
        /// CMSIS-DAP, USB DFU order, or <see cref="Interface.None"/> if none was found.
        /// </returns>
        public static Interface DetectNativeInterface()
        {
            try
            {
                if (StmStLinkDevice.ListDevices().Count > 0)
                {
                    return Interface.NativeStLink;
                }
            }
            catch
            {
                // Native ST-LINK enumeration not available on this platform.
            }

            try
            {
                if (StmSwdDevice.ListDevices().Count > 0)
                {
                    return Interface.NativeSwd;
                }
            }
            catch
            {
                // Native SWD enumeration not available on this platform.
            }

            try
            {
                if (StmNativeDfuDevice.ListDevices().Count > 0)
                {
                    return Interface.NativeDfu;
                }
            }
            catch
            {
                // Native DFU enumeration not available on this platform.
            }

            return Interface.None;
        }
    }

    /// <summary>
    /// The device connection interface.
    /// </summary>
    public enum Interface
    {
        /// <summary>
        /// None.
        /// </summary>
        None = 0,
        /// <summary>
        /// JTAG.
        /// </summary>
        Jtag,
        /// <summary>
        /// DFU.
        /// </summary>
        Dfu,
        /// <summary>
        /// Native USB DFU (WinUSB, no external tools required). Windows only.
        /// </summary>
        NativeDfu,
        /// <summary>
        /// Native SWD via CMSIS-DAP (USB HID, no external tools required).
        /// </summary>
        NativeSwd,
        /// <summary>
        /// Native SWD via ST-LINK V2/V3 (USB bulk, no external tools required).
        /// </summary>
        NativeStLink
    }
}
