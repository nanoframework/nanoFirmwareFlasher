// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading.Tasks;
using CommandLine;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using nanoFirmwareFlasher.Tests.Helpers;
using nanoFramework.Tools.FirmwareFlasher;
using nanoFramework.Tools.FirmwareFlasher.Mcuboot;

namespace nanoFirmwareFlasher.Tests
{
    /// <summary>
    /// Tests, without hardware or network, for the per-image firmware packages: nanoCLR package with the bootloader
    /// details, bootloader packages, and the decisions on what to update.
    /// </summary>
    [TestClass]
    public class FirmwarePackagingTests
    {
        private const string Target = "ORGPAL_PALTHREE";

        public TestContext TestContext { get; set; } = null!;

        // -----------------------------------------------------------------------
        // native_assemblies.json
        // -----------------------------------------------------------------------

        private static string Manifest(string? kind, string? version = null, string? minVersion = null, string clr = "2.0.2.7")
        {
            string bootloader = kind is null
                ? string.Empty
                : ", \"bootloader\": { \"kind\": \"" + kind + "\""
                    + (version is null ? "" : ", \"version\": \"" + version + "\"")
                    + (minVersion is null ? "" : ", \"minVersion\": \"" + minVersion + "\"")
                    + " }";

            return "{ \"schemaVersion\": 1, \"target\": \"" + Target + "\", \"nanoCLRVersion\": \"" + clr + "\"" + bootloader + ", \"nativeAssemblies\": [] }";
        }

        [TestMethod]
        public void Manifest_WithBootloader_IsPerImagePackage()
        {
            FirmwareManifest? manifest = FirmwareManifest.Parse(Manifest("nanoMCUboot", "1.0.0.31", "1.0.0.29"));

            Assert.IsNotNull(manifest);
            Assert.IsTrue(manifest.IsPerImagePackage);
            Assert.AreEqual(Target, manifest.Target);
            Assert.AreEqual("2.0.2.7", manifest.NanoClrVersion);
            Assert.AreEqual(BootloaderKind.NanoMcuboot, manifest.Bootloader!.Kind);
            Assert.AreEqual("1.0.0.31", manifest.Bootloader.Version);
            Assert.AreEqual("1.0.0.29", manifest.Bootloader.MinVersion);
        }

        [TestMethod]
        [DataRow("nanoBooter", "NanoBooter")]
        [DataRow("NANOMCUBOOT", "NanoMcuboot")]
        [DataRow("none", "None")]
        [DataRow("something else", "Unknown")]
        public void Manifest_Kind(string kind, string expected)
        {
            Assert.AreEqual(Enum.Parse<BootloaderKind>(expected), FirmwareManifest.Parse(Manifest(kind))!.Bootloader!.Kind);
        }

        [TestMethod]
        public void Manifest_NoneOmitsVersions()
        {
            FirmwareManifest manifest = FirmwareManifest.Parse(Manifest("none"))!;

            Assert.IsNull(manifest.Bootloader!.Version);
            Assert.IsNull(manifest.Bootloader.MinVersion);
        }

        [TestMethod]
        public void Manifest_EmptyMinVersion_NoLowerBound()
        {
            FirmwareManifest manifest = FirmwareManifest.Parse(Manifest("nanoBooter", "1.0.0.5", ""))!;

            Assert.IsNull(manifest.Bootloader!.MinVersion);
        }

        [TestMethod]
        public void Manifest_WithoutBootloader_IsV1Package()
        {
            FirmwareManifest manifest = FirmwareManifest.Parse(Manifest(null))!;

            Assert.IsFalse(manifest.IsPerImagePackage);
            Assert.AreEqual("2.0.2.7", manifest.NanoClrVersion);
        }

        [TestMethod]
        [DataRow("")]
        [DataRow("not json")]
        [DataRow("[1, 2]")]
        public void Manifest_Invalid_Null(string json)
        {
            Assert.IsNull(FirmwareManifest.Parse(json));
        }

        // -----------------------------------------------------------------------
        // Versions
        // -----------------------------------------------------------------------

        [TestMethod]
        [DataRow("2.0.2.7", "2.0.2.7")]
        [DataRow("2.0.2-preview.7", "2.0.2.7")]
        [DataRow("1.0.0+31", "1.0.0.31")]
        [DataRow(" 1.0.0.31 ", "1.0.0.31")]
        [DataRow("latest", null)]
        [DataRow("", null)]
        [DataRow(null, null)]
        public void Normalize_GivesTheVersionTheDeviceReports(string? version, string? expected)
        {
            Assert.AreEqual(expected, FirmwareVersions.Normalize(version)?.ToString());
        }

        [TestMethod]
        // newer wins, equal and older don't
        [DataRow("2.0.2.6", "2.0.2.7", null, false, true)]
        [DataRow("2.0.2.7", "2.0.2.7", null, false, false)]
        [DataRow("2.0.2.8", "2.0.2.7", null, false, false)]
        // the version asked for is installed when it's another one
        [DataRow("2.0.2.8", "2.0.2.7", null, true, true)]
        [DataRow("2.0.2.7", "2.0.2.7", null, true, false)]
        // preview package named after the CLR
        [DataRow("2.0.2.7", "2.0.2-preview.7", null, false, false)]
        [DataRow("2.0.2.6", "2.0.2-preview.7", null, false, true)]
        // device version not known, or no CLR on the device
        [DataRow(null, "2.0.2.7", null, false, true)]
        [DataRow("0.0.0.0", "2.0.2.7", null, false, true)]
        // package version not usable
        [DataRow("2.0.2.7", "weird", null, false, true)]
        // v1 preview package: the version of the CLR inside decides, not the one of the firmware
        [DataRow("2.0.1.84", "2.0.1-preview.85", "2.0.1.84", false, false)]
        [DataRow("2.0.1.83", "2.0.1-preview.85", "2.0.1.84", false, true)]
        public void ShouldUpdate(string? device, string package, string? inside, bool asked, bool expected)
        {
            Assert.AreEqual(expected, FirmwareVersions.ShouldUpdate(device, package, inside, asked));
        }

        [TestMethod]
        [DataRow("2.0.2.9", "2.0.2.7", null, true)]
        [DataRow("2.0.2.7", "2.0.2.7", null, false)]
        // unparseable manifest version: same fallback to the package version as ShouldUpdate
        [DataRow("2.0.2.9", "2.0.2.7", "weird", true)]
        [DataRow("2.0.2.7", "2.0.2.7", "weird", false)]
        [DataRow("2.0.2.9", "weird", "weird", false)]
        public void IsDeviceNewer(string device, string package, string? inside, bool expected)
        {
            Assert.AreEqual(expected, FirmwareVersions.IsDeviceNewer(device, package, inside));
        }

        [TestMethod]
        [DataRow("1.0.0.28", "1.0.0.29", true)]
        [DataRow("1.0.0.29", "1.0.0.29", false)]
        [DataRow("1.0.0.30", "1.0.0.29", false)]
        [DataRow(null, "1.0.0.29", false)]
        [DataRow("1.0.0.28", null, false)]
        public void IsOlderThan(string? version, string? minimum, bool expected)
        {
            Assert.AreEqual(expected, FirmwareVersions.IsOlderThan(version!, minimum!));
        }

        // -----------------------------------------------------------------------
        // What an update does
        // -----------------------------------------------------------------------

        private static FirmwareManifest Mcuboot(string version = "1.0.0.31", string? minVersion = "1.0.0.29") =>
            FirmwareManifest.Parse(Manifest("nanoMCUboot", version, minVersion))!;

        private static FirmwareManifest Booter(string version = "1.0.0.5", string? minVersion = null) =>
            FirmwareManifest.Parse(Manifest("nanoBooter", version, minVersion))!;

        [TestMethod]
        public void Serial_UpdatesNoBootloader()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Serial, BootloaderKind.NanoMcuboot, "1.0.0.31", null);

            Assert.AreEqual(ExitCodes.OK, plan.Result);
            Assert.IsFalse(plan.UpdateBootloader);
            Assert.AreEqual(1, plan.Skipped.Count);
            StringAssert.Contains(plan.Skipped[0], "nanoMCUboot");
        }

        [TestMethod]
        public void Serial_BootloaderVersionAsked_StillNoBootloader()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Booter(), UpdateChannel.Serial, BootloaderKind.NanoBooter, "1.0.0.5", "latest");

            Assert.IsFalse(plan.UpdateBootloader);
        }

        [TestMethod]
        public void Serial_DeviceBootloaderOlderThanMinimum_Refused()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Serial, BootloaderKind.NanoMcuboot, "1.0.0.28", null);

            Assert.AreEqual(ExitCodes.E10034, plan.Result);
            StringAssert.Contains(plan.Refusal, "1.0.0.29");
        }

        [TestMethod]
        public void Serial_DeviceBootloaderVersionUnknown_NotRefused()
        {
            Assert.AreEqual(ExitCodes.OK, FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Serial, BootloaderKind.NanoMcuboot, null, null).Result);
        }

        [TestMethod]
        public void Serial_NoMinimum_NotRefused()
        {
            Assert.AreEqual(ExitCodes.OK, FirmwareUpdatePlan.Create(Mcuboot(minVersion: null), UpdateChannel.Serial, BootloaderKind.NanoMcuboot, "0.0.0.1", null).Result);
        }

        [TestMethod]
        public void Serial_NanoBooterDeviceMcubootPackage_Refused()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Serial, BootloaderKind.NanoBooter, "1.0.0.5", null);

            Assert.AreEqual(ExitCodes.E10035, plan.Result);
            StringAssert.Contains(plan.Refusal, "JTAG");
        }

        [TestMethod]
        public void Serial_McubootDeviceNanoBooterPackage_Refused()
        {
            Assert.AreEqual(
                ExitCodes.E10035,
                FirmwareUpdatePlan.Create(Booter(), UpdateChannel.Serial, BootloaderKind.NanoMcuboot, "1.0.0.31", null).Result);
        }

        [TestMethod]
        public void Probe_McubootDevice_FlashesTheBootloaderTheClrWasBuiltWith()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.Unknown, null, null);

            Assert.AreEqual(ExitCodes.OK, plan.Result);
            Assert.IsTrue(plan.UpdateBootloader);
            Assert.AreEqual(BootloaderKind.NanoMcuboot, plan.BootloaderKind);
            Assert.AreEqual("1.0.0.31", plan.BootloaderVersion);
            Assert.IsFalse(plan.BootloaderFromClrPackage, "nanoMCUboot is only in its own package");
            Assert.AreEqual($"{Target}-nanoMCUboot", FirmwareUpdatePlan.GetBootloaderPackageName(Target, plan.BootloaderKind));
        }

        [TestMethod]
        public void Probe_NanoBooter_UsesTheBooterInTheClrPackageByDefault()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Booter(), UpdateChannel.Probe, BootloaderKind.Unknown, null, null);

            Assert.IsTrue(plan.UpdateBootloader);
            Assert.IsTrue(plan.BootloaderFromClrPackage);
            Assert.AreEqual("1.0.0.5", plan.BootloaderVersion);
            Assert.AreEqual($"{Target}-nanoBooter", FirmwareUpdatePlan.GetBootloaderPackageName(Target, plan.BootloaderKind));
        }

        [TestMethod]
        public void Probe_Latest_FromTheBootloaderPackage()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Booter(), UpdateChannel.Probe, BootloaderKind.Unknown, null, "latest");

            Assert.IsTrue(plan.UpdateBootloader);
            Assert.IsFalse(plan.BootloaderFromClrPackage);
            Assert.AreEqual("latest", plan.BootloaderVersion);
        }

        [TestMethod]
        public void Probe_ExplicitVersion_FromTheBootloaderPackage()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.Unknown, null, "1.0.0.33");

            Assert.IsTrue(plan.UpdateBootloader);
            Assert.AreEqual("1.0.0.33", plan.BootloaderVersion);
        }

        [TestMethod]
        public void Probe_ExplicitVersionOlderThanMinimum_Refused()
        {
            Assert.AreEqual(
                ExitCodes.E10034,
                FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.Unknown, null, "1.0.0.20").Result);
        }

        [TestMethod]
        public void Probe_DeviceAlreadyHasTheBootloader_Skipped()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.NanoMcuboot, "1.0.0.31", null);

            Assert.IsFalse(plan.UpdateBootloader);
            Assert.AreEqual(1, plan.Skipped.Count);
        }

        [TestMethod]
        public void Probe_DeviceHasAnotherBootloaderKind_FullReflash()
        {
            FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.NanoBooter, "1.0.0.31", null);

            Assert.AreEqual(ExitCodes.OK, plan.Result);
            Assert.IsTrue(plan.UpdateBootloader);
        }

        [TestMethod]
        public void Probe_AskedForLatest_FlashedEvenWhenDeviceHasTheKnownGoodOne()
        {
            Assert.IsTrue(FirmwareUpdatePlan.Create(Mcuboot(), UpdateChannel.Probe, BootloaderKind.NanoMcuboot, "1.0.0.31", "latest").UpdateBootloader);
        }

        [TestMethod]
        public void NoBootloader_NothingToDo()
        {
            FirmwareManifest manifest = FirmwareManifest.Parse(Manifest("none"))!;

            foreach (UpdateChannel channel in new[] { UpdateChannel.Serial, UpdateChannel.Probe })
            {
                FirmwareUpdatePlan plan = FirmwareUpdatePlan.Create(manifest, channel, BootloaderKind.Unknown, null, "latest");

                Assert.AreEqual(ExitCodes.OK, plan.Result);
                Assert.IsFalse(plan.UpdateBootloader);
                Assert.IsFalse(plan.IsLegacyPackage);
            }
        }

        [TestMethod]
        [DataRow(false)]
        [DataRow(true)]
        public void V1Package_HandledAsBefore(bool hasManifest)
        {
            FirmwareManifest? manifest = hasManifest ? FirmwareManifest.Parse(Manifest(null)) : null;

            FirmwareUpdatePlan probe = FirmwareUpdatePlan.Create(manifest, UpdateChannel.Probe, BootloaderKind.Unknown, null, null);
            FirmwareUpdatePlan serial = FirmwareUpdatePlan.Create(manifest, UpdateChannel.Serial, BootloaderKind.NanoBooter, "1.0.0.5", null);

            Assert.IsTrue(probe.IsLegacyPackage);
            Assert.IsTrue(probe.UpdateBootloader, "combined package: booter and CLR");
            Assert.IsTrue(serial.IsLegacyPackage);
            Assert.IsFalse(serial.UpdateBootloader);
            Assert.AreEqual(ExitCodes.OK, serial.Result);
        }

        // -----------------------------------------------------------------------
        // Packages (hand made zips, from the archive)
        // -----------------------------------------------------------------------

        // an Intel HEX the start address can be read from
        private const string BooterHex = ":020000040800F2\n:10000000FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF00\n:00000001FF";
        private const string ClrHex = ":020000040804EE\n:10200000FFFFFFFFFFFFFFFFFFFFFFFFFFFFFFFF00\n:00000001FF";

        private static void AddArchivePackage(string archive, string name, string version, params (string file, string content)[] files)
        {
            Directory.CreateDirectory(archive);

            string fileName = $"{name}-{version}.zip";

            using (ZipArchive zip = ZipFile.Open(Path.Combine(archive, fileName), ZipArchiveMode.Create))
            {
                foreach ((string file, string content) in files)
                {
                    using var writer = new StreamWriter(zip.CreateEntry(file).Open());
                    writer.Write(content);
                }
            }

            File.WriteAllText(
                Path.Combine(archive, $"{fileName}.json"),
                JsonSerializer.Serialize(new { IsPreview = false, Name = name, Version = version }));
        }

        [TestMethod]
        public async Task ClrPackage_WithBootloaderDetails_IsPerImage()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(
                archive,
                Target,
                "2.0.2.7",
                ("nanoCLR.hex", ClrHex),
                ("native_assemblies.json", Manifest("nanoMCUboot", "1.0.0.31", "1.0.0.29")));

            var firmware = new Stm32Firmware(Target, "2.0.2.7", false);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadAndExtractAsync(archive), output.Output);
            Assert.IsTrue(firmware.Manifest!.IsPerImagePackage);
            Assert.AreEqual(BootloaderKind.NanoMcuboot, firmware.Manifest.Bootloader!.Kind);
            Assert.IsNull(firmware.NanoBooterFile, "an MCUboot package carries no bootloader");
            Assert.IsNotNull(firmware.NanoClrFile);
            Assert.AreEqual(0x08042000u, firmware.ClrStartAddress);
        }

        [TestMethod]
        public async Task ClrPackage_WithoutBootloaderDetails_IsV1()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(
                archive,
                Target,
                "2.0.1.84",
                ("nanoBooter.hex", BooterHex),
                ("nanoCLR.hex", ClrHex),
                ("native_assemblies.json", Manifest(null, clr: "2.0.1.84")));

            var firmware = new Stm32Firmware(Target, "2.0.1.84", false);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadAndExtractAsync(archive), output.Output);
            Assert.IsFalse(firmware.Manifest!.IsPerImagePackage);
            Assert.IsNotNull(firmware.NanoBooterFile);
            Assert.IsNotNull(firmware.NanoClrFile);
        }

        [TestMethod]
        public async Task ClrPackage_WithoutManifest_IsV1()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, Target, "1.8.0.1", ("nanoBooter.hex", BooterHex), ("nanoCLR.hex", ClrHex));

            var firmware = new Stm32Firmware(Target, "1.8.0.1", false);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadAndExtractAsync(archive), output.Output);
            Assert.IsNull(firmware.Manifest);
        }

        [TestMethod]
        [DataRow("nanoMCUboot")]
        [DataRow("nanoBooter")]
        public async Task BootloaderPackage_LatestFromArchive_IsTheOneWithItsOwnVersion(string image)
        {
            BootloaderKind kind = image == "nanoMCUboot" ? BootloaderKind.NanoMcuboot : BootloaderKind.NanoBooter;

            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, $"{Target}-{image}", "1.0.0.30", ($"{image}.hex", BooterHex));
            AddArchivePackage(archive, $"{Target}-{image}", "1.0.0.31", ($"{image}.hex", BooterHex));
            // the nanoCLR package has a higher version, it must not be taken for a bootloader
            AddArchivePackage(archive, Target, "2.0.2.7", ("nanoCLR.hex", ClrHex));

            var bootloader = new BootloaderFirmware(Target, kind, "latest", false);

            Assert.AreEqual(ExitCodes.OK, await bootloader.DownloadBootloaderAsync(archive), output.Output);
            Assert.AreEqual("1.0.0.31", bootloader.Version);
            Assert.IsTrue(bootloader.BootloaderHexFile!.EndsWith($"{image}.hex"));
            Assert.AreEqual(0x08000000u, bootloader.BootloaderStartAddress);
        }

        [TestMethod]
        public async Task ClrPackage_SignedForMcuboot_HexIsFound()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, Target, "2.0.2.7", ("nanoCLR.signed.hex", ClrHex), ("nanoCLR.signed.bin", "signed"));

            var package = new McubootFirmware(Target, "2.0.2.7", false);

            Assert.AreEqual(ExitCodes.OK, await package.DownloadAndExtractAsync(archive), output.Output);
            Assert.IsTrue(package.NanoClrFile!.EndsWith("nanoCLR.signed.hex"));
            Assert.IsTrue(package.NanoClrFileBinary.EndsWith("nanoCLR.signed.bin"));
        }

        [TestMethod]
        public async Task BootloaderPackage_ExplicitVersion_Taken()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, $"{Target}-nanoMCUboot", "1.0.0.30", ("nanoMCUboot.hex", BooterHex));
            AddArchivePackage(archive, $"{Target}-nanoMCUboot", "1.0.0.31", ("nanoMCUboot.hex", BooterHex));

            var bootloader = new BootloaderFirmware(Target, BootloaderKind.NanoMcuboot, "1.0.0.30", false);

            Assert.AreEqual(ExitCodes.OK, await bootloader.DownloadBootloaderAsync(archive), output.Output);
            Assert.AreEqual("1.0.0.30", bootloader.Version);
        }

        [TestMethod]
        public async Task BootloaderPackage_WithoutTheImage_Fails()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, $"{Target}-nanoMCUboot", "1.0.0.31", ("something.hex", BooterHex));

            var bootloader = new BootloaderFirmware(Target, BootloaderKind.NanoMcuboot, "1.0.0.31", false);

            Assert.AreEqual(ExitCodes.E9007, await bootloader.DownloadBootloaderAsync(archive));
        }

        [TestMethod]
        public async Task BootloaderPackage_NotInArchive_E9015()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, Target, "2.0.2.7", ("nanoCLR.hex", ClrHex));

            var bootloader = new BootloaderFirmware(Target, BootloaderKind.NanoMcuboot, "latest", false);

            Assert.AreEqual(ExitCodes.E9015, await bootloader.DownloadBootloaderAsync(archive));
        }

        [TestMethod]
        public void Archive_ListDoesNotShowBootloaderPackages()
        {
            using var output = new OutputWriterHelper();
            string archive = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "archive");

            AddArchivePackage(archive, Target, "2.0.2.7", ("nanoCLR.hex", ClrHex));
            AddArchivePackage(archive, $"{Target}-nanoMCUboot", "1.0.0.31", ("nanoMCUboot.hex", BooterHex));
            AddArchivePackage(archive, $"{Target}-nanoBooter", "1.0.0.5", ("nanoBooter.hex", BooterHex));

            var targets = new FirmwareArchiveManager(archive).GetTargetList(false, null, VerbosityLevel.Quiet);

            Assert.AreEqual(1, targets.Count);
            Assert.AreEqual(Target, targets[0].Name);
        }

        [TestMethod]
        [DataRow("ORGPAL_PALTHREE-nanoBooter", true)]
        [DataRow("ORGPAL_PALTHREE-nanoMCUboot", true)]
        [DataRow("ORGPAL_PALTHREE-nanomcuboot", true)]
        [DataRow("ORGPAL_PALTHREE", false)]
        [DataRow("ESP32_PSRAM_REV0", false)]
        [DataRow(null, false)]
        public void IsBootloaderPackageName(string? name, bool expected)
        {
            Assert.AreEqual(expected, FirmwarePackage.IsBootloaderPackageName(name!));
        }

        // -----------------------------------------------------------------------
        // Command line
        // -----------------------------------------------------------------------

        private static ParserResult<object> Parse(params string[] args) =>
            new Parser(config => config.HelpWriter = null).ParseArguments<FlashOptions, DeployOptions>(args);

        [TestMethod]
        public void Flash_ClrVersionAndBooterVersion_Parsed()
        {
            var options = (FlashOptions)Parse("flash", "--target", Target, "--jtag", "--clrversion", "2.0.2.7", "--booterversion", "latest").Value;

            Assert.AreEqual("2.0.2.7", options.ClrVersion);
            Assert.AreEqual("latest", options.BooterVersion);
            Assert.IsNull(FlashOptions.Validate(options));

            Options legacy = options.ToLegacyOptions();

            Assert.AreEqual("2.0.2.7", legacy.FwVersion);
            Assert.AreEqual("latest", legacy.BooterVersion);
        }

        [TestMethod]
        public void Flash_FwVersion_StillWorks()
        {
            var options = (FlashOptions)Parse("flash", "--target", Target, "--fwversion", "2.0.2.7").Value;

            Assert.AreEqual("2.0.2.7", options.ToLegacyOptions().FwVersion);
            Assert.IsNull(options.ToLegacyOptions().BooterVersion);
        }

        [TestMethod]
        public void Flash_FwVersionAndClrVersionDiffer_Invalid()
        {
            var options = (FlashOptions)Parse("flash", "--target", Target, "--fwversion", "2.0.2.7", "--clrversion", "2.0.2.8").Value;

            Assert.IsNotNull(FlashOptions.Validate(options));
        }

        [TestMethod]
        public void Flash_BooterVersionWithMcuboot_Invalid()
        {
            var options = (FlashOptions)Parse("flash", "--serialport", "COM3", "--mcuboot", "--booterversion", "latest").Value;

            StringAssert.Contains(FlashOptions.Validate(options), "booterversion");
        }

        [TestMethod]
        public void Tokenizer_BareKeywords()
        {
            string[] args = VerbTokenizer.Normalize(["flash", "target", Target, "jtag", "clrversion", "2.0.2.7", "booterversion", "latest"]);
            var options = (FlashOptions)Parse(args).Value;

            Assert.AreEqual("2.0.2.7", options.ClrVersion);
            Assert.AreEqual("latest", options.BooterVersion);
        }

        [TestMethod]
        public void ReadBootloaderInfo_FromTargetZip()
        {
            string dir = Path.Combine(Path.GetTempPath(), "nanoff-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);

            try
            {
                string zipPath = Path.Combine(dir, "T-1.0.0.1.zip");
                using (ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Create))
                {
                    using var writer = new StreamWriter(zip.CreateEntry("native_assemblies.json").Open());
                    writer.Write("{\"schemaVersion\":1,\"bootloader\":{\"kind\":\"nanoMCUboot\",\"version\":\"1.2.3.4\"}}");
                }

                BootloaderInfo info = FirmwareArchiveManager.ReadBootloaderInfo(zipPath);

                Assert.IsNotNull(info);
                Assert.AreEqual(BootloaderKind.NanoMcuboot, info.Kind);
                Assert.AreEqual("1.2.3.4", info.Version);
                Assert.IsNull(FirmwareArchiveManager.ReadBootloaderInfo(Path.Combine(dir, "missing.zip")));
            }
            finally
            {
                Directory.Delete(dir, true);
            }
        }
    }
}
