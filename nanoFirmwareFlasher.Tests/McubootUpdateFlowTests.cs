// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

#nullable disable

using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text.Json;
using System.Threading.Tasks;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using nanoFirmwareFlasher.Tests.Helpers;
using nanoFramework.Tools.FirmwareFlasher;
using nanoFramework.Tools.FirmwareFlasher.Mcuboot;

namespace nanoFirmwareFlasher.Tests
{
    /// <summary>
    /// Tests, without hardware, for updating an MCUboot device: firmware package, target cross-check,
    /// switching to serial recovery and finding the device there.
    /// </summary>
    [TestClass]
    public class McubootUpdateFlowTests
    {
        private const string Target = "ORGPAL_PALTHREE";
        private const string FwVersion = "1.2.3.4";

        public TestContext TestContext { get; set; }

        // port names are unique so tests running in parallel don't wait for each other's port
        private readonly string _port = $"COM_NANOFF_{Guid.NewGuid():N}";
        private readonly string _newPort = $"COM_NANOFF_NEW_{Guid.NewGuid():N}";

        // -----------------------------------------------------------------------
        // Finding the device in serial recovery
        // -----------------------------------------------------------------------

        private McubootRecoveryDevice Find(FakeDeviceAccess access) =>
            McubootRecovery.FindRecoveryDevice(access, _port, [_port, "COM_OTHER"], Target, TimeSpan.Zero, TimeSpan.Zero);

        [TestMethod]
        [DataRow(Target)]
        [DataRow(null)]
        public void FindRecoveryDevice_OriginalPort_Taken(string reportedTarget)
        {
            var access = new FakeDeviceAccess();
            access.Recovery[_port] = reportedTarget;

            Assert.AreEqual(_port, Find(access)?.PortName);
        }

        [TestMethod]
        public void FindRecoveryDevice_NewPortWithSameTarget_Taken()
        {
            var access = new FakeDeviceAccess { Ports = [_port, "COM_OTHER", _newPort] };
            access.Recovery[_newPort] = Target;

            Assert.AreEqual(_newPort, Find(access)?.PortName);
        }

        [TestMethod]
        [DataRow("ANOTHER_TARGET")]
        [DataRow(null)]
        public void FindRecoveryDevice_NewPortWithoutSameTarget_Ignored(string reportedTarget)
        {
            var access = new FakeDeviceAccess { Ports = [_port, "COM_OTHER", _newPort] };
            access.Recovery[_newPort] = reportedTarget;

            Assert.IsNull(Find(access));
        }

        [TestMethod]
        public void FindRecoveryDevice_PortThatAlreadyExisted_Ignored()
        {
            var access = new FakeDeviceAccess { Ports = [_port, "COM_OTHER"] };
            access.Recovery["COM_OTHER"] = Target;

            Assert.IsNull(Find(access));
        }

        [TestMethod]
        public void IsMcubootDevice_RunningWithoutMcuboot_False()
        {
            var access = new FakeDeviceAccess { Running = new FakeRunningDevice { HasMcuboot = false } };

            Assert.IsFalse(McubootRecovery.IsMcubootDevice(access, _port));
        }

        // -----------------------------------------------------------------------
        // Firmware package
        // -----------------------------------------------------------------------

        [TestMethod]
        public async Task Firmware_SignedImageFromCache_ReturnsIt()
        {
            using var output = new OutputWriterHelper();
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", image);

            var firmware = new McubootFirmware(Target, FwVersion, false);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadSignedClrAsync(null));
            CollectionAssert.AreEqual(image, firmware.SignedClrImage);
        }

        [TestMethod]
        public async Task Firmware_SignedImageNamedSigned_IsUsed()
        {
            using var output = new OutputWriterHelper();
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", image, "nanoCLR.signed.bin");

            var firmware = new McubootFirmware(Target, FwVersion, false);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadSignedClrAsync(null));
            CollectionAssert.AreEqual(image, firmware.SignedClrImage);
        }

        [TestMethod]
        public async Task Firmware_UnsignedImage_ReturnsE10029()
        {
            using var output = new OutputWriterHelper();
            TestDirectoryHelper.GetTestDirectory(TestContext);
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", new byte[1024]);

            var firmware = new McubootFirmware(Target, FwVersion, false);

            Assert.AreEqual(ExitCodes.E10029, await firmware.DownloadSignedClrAsync(null));
            Assert.IsNull(firmware.SignedClrImage);
        }

        [TestMethod]
        public async Task Firmware_ImageNotMatchingItsHash_ReturnsE10025()
        {
            using var output = new OutputWriterHelper();
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            image[0x400] ^= 0xFF; // first byte of the payload
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", image);

            var firmware = new McubootFirmware(Target, FwVersion, false);

            Assert.AreEqual(ExitCodes.E10025, await firmware.DownloadSignedClrAsync(null));
            Assert.IsNull(firmware.SignedClrImage);
        }

        [TestMethod]
        [DataRow(false, "1.2.3.4")]
        [DataRow(true, "1.2.3-preview.10")]
        public async Task Firmware_FromArchive_HonoursPreview(bool preview, string expectedVersion)
        {
            using var output = new OutputWriterHelper();
            string directory = TestDirectoryHelper.GetTestDirectory(TestContext);
            string archive = Path.Combine(directory, "archive");
            byte[] image = CreateSignedImage(directory);

            AddArchivePackage(archive, "1.2.3.4", false, image);
            AddArchivePackage(archive, "1.2.3-preview.9", true, image);
            AddArchivePackage(archive, "1.2.3-preview.10", true, image);

            var firmware = new McubootFirmware(Target, null, preview);

            Assert.AreEqual(ExitCodes.OK, await firmware.DownloadSignedClrAsync(archive), output.Output);
            Assert.AreEqual(expectedVersion, firmware.Version);
        }

        // -----------------------------------------------------------------------
        // Update flow
        // -----------------------------------------------------------------------

        private Task<ExitCodes> UpdateAsync(FakeDeviceAccess access, string target = null, string image = null) =>
            new McubootManager(
                new Options
                {
                    SerialPort = _port,
                    Update = true,
                    TargetName = target,
                    ClrFile = image,
                    FwVersion = FwVersion,
                },
                VerbosityLevel.Normal)
            {
                DeviceAccess = access,
                RecoveryTimeout = TimeSpan.Zero,
            }.ProcessAsync();

        [TestMethod]
        public async Task Update_NoDevice_ReturnsE10005()
        {
            using var output = new OutputWriterHelper();

            Assert.AreEqual(ExitCodes.E10005, await UpdateAsync(new FakeDeviceAccess()));
        }

        [TestMethod]
        public async Task Update_RunningDeviceOfAnotherTarget_NotRebooted()
        {
            using var output = new OutputWriterHelper();
            var device = new FakeRunningDevice();

            Assert.AreEqual(ExitCodes.E10030, await UpdateAsync(new FakeDeviceAccess { Running = device }, "ANOTHER_TARGET"));
            Assert.IsFalse(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_RecoveryDeviceOfAnotherTarget_ReturnsE10030()
        {
            using var output = new OutputWriterHelper();
            var access = new FakeDeviceAccess();
            access.Recovery[_port] = Target;

            Assert.AreEqual(ExitCodes.E10030, await UpdateAsync(access, "ANOTHER_TARGET"));
        }

        [TestMethod]
        public async Task Update_RecoveryDeviceWithoutTarget_AsksForIt()
        {
            using var output = new OutputWriterHelper();
            var access = new FakeDeviceAccess();
            access.Recovery[_port] = null;

            Assert.AreEqual(ExitCodes.E9000, await UpdateAsync(access));
            StringAssert.Contains(output.Output, "'target'");
        }

        [TestMethod]
        public async Task Update_DeviceWithoutMcuboot_ReturnsE10032()
        {
            using var output = new OutputWriterHelper();
            var device = new FakeRunningDevice { HasMcuboot = false };

            Assert.AreEqual(ExitCodes.E10032, await UpdateAsync(new FakeDeviceAccess { Running = device }));
            Assert.IsFalse(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_AlreadyOnRequestedVersion_NotRebooted()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache();
            var device = new FakeRunningDevice { ClrVersion = FwVersion };

            Assert.AreEqual(ExitCodes.OK, await UpdateAsync(new FakeDeviceAccess { Running = device }), output.Output);
            Assert.IsFalse(device.Rebooted);
            StringAssert.Contains(output.Output, "Nothing to update");
        }

        [TestMethod]
        public async Task Update_AlreadyOnVersionOfPreviewImage_NotRebooted()
        {
            using var output = new OutputWriterHelper();

            // the package is named after the preview, the image inside carries the version of the build
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            AddPackage(CacheDirectory, $"{Target}-1.2.3-preview.5-preview.zip", image);

            var device = new FakeRunningDevice { ClrVersion = FwVersion };
            var options = new Options
            {
                SerialPort = _port,
                Update = true,
                Preview = true,
                FwVersion = "1.2.3-preview.5",
            };
            var manager = new McubootManager(options, VerbosityLevel.Normal) { DeviceAccess = new FakeDeviceAccess { Running = device } };

            Assert.AreEqual(ExitCodes.OK, await manager.ProcessAsync(), output.Output);
            Assert.IsFalse(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_UnsignedPackage_NotRebooted()
        {
            using var output = new OutputWriterHelper();
            TestDirectoryHelper.GetTestDirectory(TestContext);
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", new byte[1024]);
            var device = new FakeRunningDevice();

            Assert.AreEqual(ExitCodes.E10029, await UpdateAsync(new FakeDeviceAccess { Running = device }));
            Assert.IsFalse(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_RebootRejected_ReturnsE10032()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache();
            var device = new FakeRunningDevice { AcceptsReboot = false };

            Assert.AreEqual(ExitCodes.E10032, await UpdateAsync(new FakeDeviceAccess { Running = device }));
        }

        [TestMethod]
        public async Task Update_RebootNotAcknowledgedButDeviceShowsUp_UploadsThere()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache();
            var access = new FakeDeviceAccess { Ports = [_port] };
            access.Running = new FakeRunningDevice
            {
                AcceptsReboot = false,
                RecoversWithoutAck = true,
                OnReboot = () =>
                {
                    access.Ports = [_newPort];
                    access.Recovery[_newPort] = Target;
                }
            };

            // there is no such port, so the upload fails when opening it
            Assert.AreEqual(ExitCodes.E10005, await UpdateAsync(access), output.Output);
            StringAssert.Contains(output.Output, $"Failed to open SMP connection on {_newPort}");
        }

        [TestMethod]
        public async Task Update_DeviceDoesNotShowUp_ReturnsE10033()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache();
            var device = new FakeRunningDevice();

            Assert.AreEqual(ExitCodes.E10033, await UpdateAsync(new FakeDeviceAccess { Running = device }));
            Assert.IsTrue(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_DeviceShowsUpAtNewPort_UploadsThere()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache();
            var access = new FakeDeviceAccess { Ports = [_port] };
            access.Running = new FakeRunningDevice
            {
                OnReboot = () =>
                {
                    access.Ports = [_newPort];
                    access.Recovery[_newPort] = Target;
                }
            };

            // there is no such port, so the upload fails when opening it
            Assert.AreEqual(ExitCodes.E10005, await UpdateAsync(access), output.Output);
            StringAssert.Contains(output.Output, $"Failed to open SMP connection on {_newPort}");
        }

        // -----------------------------------------------------------------------
        // Per-image packages (native_assemblies.json with bootloader details)
        // -----------------------------------------------------------------------

        private static string Manifest(string kind, string version = null, string minVersion = null) =>
            "{ \"schemaVersion\": 1, \"target\": \"" + Target + "\", \"nanoCLRVersion\": \"" + FwVersion + "\", \"bootloader\": { \"kind\": \"" + kind + "\""
            + (version is null ? "" : ", \"version\": \"" + version + "\"")
            + (minVersion is null ? "" : ", \"minVersion\": \"" + minVersion + "\"")
            + " } }";

        private void AddSignedPackageToCache(string manifestJson)
        {
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", image);

            string zipPath = Path.Combine(CacheDirectory, $"{Target}-{FwVersion}.zip");
            using ZipArchive zip = ZipFile.Open(zipPath, ZipArchiveMode.Update);
            using var writer = new StreamWriter(zip.CreateEntry("native_assemblies.json").Open());
            writer.Write(manifestJson);
        }

        [TestMethod]
        public async Task Update_PackageForNanoBooter_RefusedBeforeTouchingDevice()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache(Manifest("nanoBooter", "1.0.0.5"));
            var device = new FakeRunningDevice();

            Assert.AreEqual(ExitCodes.E10035, await UpdateAsync(new FakeDeviceAccess { Running = device }), output.Output);
            Assert.IsFalse(device.Rebooted);
        }

        [TestMethod]
        public async Task Update_DeviceBootloaderOlderThanMinimum_RefusedBeforeTouchingDevice()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache(Manifest("nanoMCUboot", "1.0.0.31", "1.0.0.29"));
            var device = new FakeRunningDevice { BooterVersion = "1.0.0.28" };

            Assert.AreEqual(ExitCodes.E10034, await UpdateAsync(new FakeDeviceAccess { Running = device }), output.Output);
            Assert.IsFalse(device.Rebooted);
            StringAssert.Contains(output.Output, "1.0.0.29");
        }

        [TestMethod]
        public async Task Update_DeviceBootloaderAtMinimum_UpdatesClrOnly()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache(Manifest("nanoMCUboot", "1.0.0.31", "1.0.0.29"));
            var device = new FakeRunningDevice { BooterVersion = "1.0.0.29" };

            // goes on to switch the device to serial recovery; it doesn't show up, which is where this test ends
            Assert.AreEqual(ExitCodes.E10033, await UpdateAsync(new FakeDeviceAccess { Running = device }), output.Output);
            Assert.IsTrue(device.Rebooted);
            StringAssert.Contains(output.Output, "Updating nanoCLR 1.0.0.0 to " + FwVersion);
            StringAssert.Contains(output.Output, "Skipped nanoMCUboot");
        }

        [TestMethod]
        public async Task Update_DeviceHasNewerClr_NotUpdatedWhenNoVersionAsked()
        {
            using var output = new OutputWriterHelper();
            string directory = TestDirectoryHelper.GetTestDirectory(TestContext);
            string archive = Path.Combine(directory, "archive");

            AddArchivePackage(archive, FwVersion, false, CreateSignedImage(directory));

            var device = new FakeRunningDevice { ClrVersion = "1.2.3.9" };
            var manager = new McubootManager(
                new Options { SerialPort = _port, Update = true, FromFwArchive = true, FwArchivePath = archive },
                VerbosityLevel.Normal)
            {
                DeviceAccess = new FakeDeviceAccess { Running = device },
                RecoveryTimeout = TimeSpan.Zero,
            };

            Assert.AreEqual(ExitCodes.OK, await manager.ProcessAsync(), output.Output);
            Assert.IsFalse(device.Rebooted);
            StringAssert.Contains(output.Output, "Nothing to update");
        }

        [TestMethod]
        public async Task Update_ExplicitOlderVersion_Installed()
        {
            using var output = new OutputWriterHelper();
            AddSignedPackageToCache(Manifest("nanoMCUboot", "1.0.0.31"));
            var device = new FakeRunningDevice { ClrVersion = "1.2.3.9" };

            // the version is asked for: install it, even if the device has a newer one
            Assert.AreEqual(ExitCodes.E10033, await UpdateAsync(new FakeDeviceAccess { Running = device }), output.Output);
            Assert.IsTrue(device.Rebooted);
        }

        // -----------------------------------------------------------------------
        // Helpers
        // -----------------------------------------------------------------------

        private static string CacheDirectory => Path.Combine(FirmwarePackage.LocationPathBase, Target);

        private void AddSignedPackageToCache()
        {
            byte[] image = CreateSignedImage(TestDirectoryHelper.GetTestDirectory(TestContext));
            AddPackage(CacheDirectory, $"{Target}-{FwVersion}.zip", image);
        }

        private static byte[] CreateSignedImage(string directory)
        {
            string key = Path.Combine(directory, "key.pem");
            string input = Path.Combine(directory, "image.bin");
            string output = Path.Combine(directory, "image.signed.bin");
            var manager = new McubootImageManager(key, 0x10000, 0x400, 16);

            File.WriteAllBytes(input, new byte[1024]);

            Assert.AreEqual(ExitCodes.OK, manager.GenerateSigningKey(key));
            Assert.AreEqual(ExitCodes.OK, manager.SignImage(input, output, FwVersion));

            return File.ReadAllBytes(output);
        }

        private static void AddPackage(string directory, string fileName, byte[] clrImage, string entryName = "nanoCLR.bin")
        {
            Directory.CreateDirectory(directory);

            using ZipArchive zip = ZipFile.Open(Path.Combine(directory, fileName), ZipArchiveMode.Create);
            using Stream entry = zip.CreateEntry(entryName).Open();

            entry.Write(clrImage, 0, clrImage.Length);
        }

        private static void AddArchivePackage(string archive, string version, bool preview, byte[] clrImage)
        {
            string fileName = $"{Target}-{version}{(preview ? "-preview" : "")}.zip";

            AddPackage(archive, fileName, clrImage);

            File.WriteAllText(
                Path.Combine(archive, $"{fileName}.json"),
                JsonSerializer.Serialize(new { IsPreview = preview, Name = Target, Version = version }));
        }

        private sealed class FakeDeviceAccess : IMcubootDeviceAccess
        {
            public string[] Ports { get; set; } = [];

            // port name to the target name reported in serial recovery
            public Dictionary<string, string> Recovery { get; } = [];

            public FakeRunningDevice Running { get; set; }

            public string[] GetPortNames() => Ports;

            public McubootRecoveryDevice ProbeRecovery(string portName) =>
                Recovery.TryGetValue(portName, out string target) ? new McubootRecoveryDevice(portName, target) : null;

            public IMcubootRunningDevice ConnectRunning(string portName) => Running;
        }

        private sealed class FakeRunningDevice : IMcubootRunningDevice
        {
            public string TargetName => Target;

            public bool HasMcuboot { get; set; } = true;

            public string ClrVersion { get; set; } = "1.0.0.0";

            public string BooterVersion { get; set; }

            public bool AcceptsReboot { get; set; } = true;

            // resets without acknowledging the request
            public bool RecoversWithoutAck { get; set; }

            public bool Rebooted { get; private set; }

            public Action OnReboot { get; set; }

            public bool RebootToRecovery()
            {
                Rebooted = AcceptsReboot || RecoversWithoutAck;

                if (AcceptsReboot || RecoversWithoutAck)
                {
                    OnReboot?.Invoke();
                }

                return AcceptsReboot;
            }

            public void Dispose()
            {
                // nothing to release
            }
        }
    }

    /// <summary>
    /// Tests for the <c>progress json</c> output. It takes over the console, so these can't run in parallel with other tests.
    /// </summary>
    [TestClass]
    [DoNotParallelize]
    public class ProgressJsonTests
    {
        public TestContext TestContext { get; set; }

        // runs the action with the console captured
        private static (string stdout, string stderr) Capture(Action action)
        {
            TextWriter originalOut = Console.Out;
            TextWriter originalError = Console.Error;
            using var stdout = new StringWriter();
            using var stderr = new StringWriter();

            try
            {
                Console.SetOut(stdout);
                Console.SetError(stderr);

                action();
            }
            finally
            {
                Console.SetOut(originalOut);
                Console.SetError(originalError);
            }

            return (stdout.ToString(), stderr.ToString());
        }

        private static List<JsonElement> ParseLines(string text)
        {
            List<JsonElement> lines = [];

            foreach (string line in text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                lines.Add(JsonSerializer.Deserialize<JsonElement>(line));
            }

            return lines;
        }

        [TestMethod]
        public void Events_OnePerLine_ResultLast()
        {
            (string stdout, string stderr) = Capture(() =>
            {
                ProgressReporter.Start();
                ProgressReporter.Stage("download", "ORGPAL_PALTHREE");
                ProgressReporter.Stage("upload");
                ProgressReporter.Upload(42, 1000, 2400);
                ProgressReporter.Upload(42, 1001, 2400);
                Console.WriteLine("for people");
                ProgressReporter.SerialPort("COM11");
                ProgressReporter.Complete(ExitCodes.OK, null);
            });

            List<JsonElement> lines = ParseLines(stdout);

            Assert.HasCount(4, lines);
            Assert.AreEqual(1, lines[0].GetProperty("v").GetInt32());
            Assert.AreEqual("stage", lines[0].GetProperty("event").GetString());
            Assert.AreEqual("ORGPAL_PALTHREE", lines[0].GetProperty("target").GetString());
            Assert.AreEqual("upload", lines[2].GetProperty("stage").GetString());
            Assert.AreEqual(42, lines[2].GetProperty("percent").GetInt32());
            Assert.AreEqual("result", lines[3].GetProperty("event").GetString());
            Assert.AreEqual(0, lines[3].GetProperty("exitCode").GetInt32());
            Assert.AreEqual("OK", lines[3].GetProperty("code").GetString());
            Assert.AreEqual("COM11", lines[3].GetProperty("serialPort").GetString());
            StringAssert.Contains(stderr, "for people");
        }

        [TestMethod]
        public void Command_Failure_StdoutIsOnlyJson()
        {
            string image = Path.Combine(TestDirectoryHelper.GetTestDirectory(TestContext), "missing.bin");
            int exitCode = 0;

            (string stdout, string stderr) = Capture(() =>
                exitCode = Program.Main(["flash", "serialport", "COM_NANOFF_TEST", "image", image, "mcuboot", "progress", "json", "suppressnanoffversioncheck"])
                    .GetAwaiter().GetResult());

            Assert.AreEqual((int)ExitCodes.E10003, exitCode);

            JsonElement result = ParseLines(stdout)[^1];

            Assert.AreEqual("result", result.GetProperty("event").GetString());
            Assert.AreEqual("E10003", result.GetProperty("code").GetString());
            StringAssert.Contains(result.GetProperty("message").GetString(), "Image file not found");
            StringAssert.Contains(stderr, "Image file not found");
        }
    }
}
