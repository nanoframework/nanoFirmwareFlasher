// Licensed to the .NET Foundation under one or more agreements.
// The .NET Foundation licenses this file to you under the MIT license.

using System;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using McuImageSigner;
using Microsoft.VisualStudio.TestTools.UnitTesting;
using nanoFirmwareFlasher.Tests.Helpers;
using nanoFramework.Tools.FirmwareFlasher;
using nanoFramework.Tools.FirmwareFlasher.Mcuboot;

namespace nanoFirmwareFlasher.Tests
{
    /// <summary>
    /// Unit tests for <see cref="McubootImageManager.SignImage"/>,
    /// <see cref="McubootImageManager.GenerateSigningKey"/>,
    /// <see cref="McubootImageManager.ExtractPublicKey"/> and
    /// <see cref="McubootImageManager.FormatImageVersion"/>.
    /// </summary>
    [TestClass]
    public class McubootImageManagerSigningTests
    {
        // Same parameters as mcuboot scripts/tests/test_keys.py::test_sign_verify.
        private const int HeaderSize = 0x400;
        private const int SlotSize = 0x10000;
        private const int WriteAlign = 16;
        private const int ImageSizeBytes = 1024;

        public TestContext TestContext { get; set; }

        private static McubootImageManager CreateManager(
            string keyPath = "test-key.pem",
            int slotSize = SlotSize)
            => new McubootImageManager(keyPath, slotSize, HeaderSize, WriteAlign);

        // key, unsigned image and signed image paths in a directory of their own
        private (string key, string input, string output) CreateFiles()
        {
            string directory = TestDirectoryHelper.GetTestDirectory(TestContext);
            string input = Path.Combine(directory, "image.bin");

            File.WriteAllBytes(input, new byte[ImageSizeBytes]);

            return (Path.Combine(directory, "key.pem"), input, Path.Combine(directory, "image.signed.bin"));
        }

        // -----------------------------------------------------------------------
        // FormatImageVersion — pure string conversion
        // -----------------------------------------------------------------------

        [TestMethod]
        public void FormatImageVersion_TypicalVersion_ReturnsPlusForBuild()
        {
            string result = McubootImageManager.FormatImageVersion("1.12.0.45");
            Assert.AreEqual("1.12.0+45", result);
        }

        [TestMethod]
        public void FormatImageVersion_ZeroBuild_ReturnsPlusSeparator()
        {
            string result = McubootImageManager.FormatImageVersion("2.0.0.0");
            Assert.AreEqual("2.0.0+0", result);
        }

        [TestMethod]
        public void FormatImageVersion_LargeNumbers_ConvertedCorrectly()
        {
            string result = McubootImageManager.FormatImageVersion("255.255.65535.4294967295");
            Assert.AreEqual("255.255.65535+4294967295", result);
        }

        [TestMethod]
        public void FormatImageVersion_SingleDigitParts_ReturnsPlusSeparator()
        {
            string result = McubootImageManager.FormatImageVersion("1.2.3.4");
            Assert.AreEqual("1.2.3+4", result);
        }

        [TestMethod]
        public void FormatImageVersion_ZeroVersion_ReturnsPlusSeparator()
        {
            string result = McubootImageManager.FormatImageVersion("0.0.0.0");
            Assert.AreEqual("0.0.0+0", result);
        }

        // -----------------------------------------------------------------------
        // SignImage — argument validation
        // -----------------------------------------------------------------------

        [TestMethod]
        public void SignImage_NullInputPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().SignImage(null, "output.bin", "1.0.0.0"));
        }

        [TestMethod]
        public void SignImage_NullOutputPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().SignImage("input.bin", null, "1.0.0.0"));
        }

        [TestMethod]
        public void SignImage_NullVersion_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().SignImage("input.bin", "output.bin", null));
        }

        // -----------------------------------------------------------------------
        // Argument validation
        // -----------------------------------------------------------------------

        [TestMethod]
        public void GenerateSigningKey_NullOutputPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().GenerateSigningKey(null));
        }

        [TestMethod]
        public void ExtractPublicKey_NullSigningKeyPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().ExtractPublicKey(null, "root-pub-key.c"));
        }

        [TestMethod]
        public void ExtractPublicKey_NullOutputPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => CreateManager().ExtractPublicKey("my-key.pem", null));
        }

        [TestMethod]
        public void Constructor_NullSigningKeyPath_ThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => new McubootImageManager(
                signingKeyPath: null,
                slotSize: SlotSize));
        }

        // -----------------------------------------------------------------------
        // Key generation and public key
        // -----------------------------------------------------------------------

        [TestMethod]
        public void GenerateSigningKey_WritesEcdsaP256PrivateKey()
        {
            (string keyPath, _, _) = CreateFiles();

            Assert.AreEqual(ExitCodes.OK, CreateManager(keyPath).GenerateSigningKey(keyPath));

            using SigningKey key = SigningKey.Load(keyPath);
            Assert.AreEqual(KeyType.EcdsaP256, key.Type);
            Assert.IsTrue(key.HasPrivateKey);
        }

        [TestMethod]
        public void GenerateSigningKey_ExistingFile_ReturnsE10004AndKeepsIt()
        {
            (string keyPath, _, _) = CreateFiles();
            File.WriteAllText(keyPath, "precious");

            Assert.AreEqual(ExitCodes.E10004, CreateManager(keyPath).GenerateSigningKey(keyPath));
            Assert.AreEqual("precious", File.ReadAllText(keyPath));
        }

        [TestMethod]
        public void ExtractPublicKey_WritesCSourceArray()
        {
            (string keyPath, _, string outputPath) = CreateFiles();
            McubootImageManager manager = CreateManager(keyPath);
            Assert.AreEqual(ExitCodes.OK, manager.GenerateSigningKey(keyPath));

            Assert.AreEqual(ExitCodes.OK, manager.ExtractPublicKey(keyPath, outputPath));

            StringAssert.Contains(File.ReadAllText(outputPath), "const unsigned char ecdsa_pub_key[]");
        }

        [TestMethod]
        public void ExtractPublicKey_MissingKey_ReturnsE10004()
        {
            (string keyPath, _, string outputPath) = CreateFiles();

            Assert.AreEqual(ExitCodes.E10004, CreateManager(keyPath).ExtractPublicKey(keyPath, outputPath));
            Assert.IsFalse(File.Exists(outputPath));
        }

        // -----------------------------------------------------------------------
        // Signing
        // -----------------------------------------------------------------------

        [TestMethod]
        public void SignImage_ProducesVerifiableImage()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            McubootImageManager manager = CreateManager(keyPath);
            Assert.AreEqual(ExitCodes.OK, manager.GenerateSigningKey(keyPath));

            Assert.AreEqual(ExitCodes.OK, manager.SignImage(inputPath, outputPath, "1.2.3.4"));

            byte[] signedImage = File.ReadAllBytes(outputPath);

            using SigningKey key = SigningKey.Load(keyPath);
            ImageVerification verification = ImageVerifier.Verify(signedImage, key);
            Assert.AreEqual(VerifyResult.Ok, verification.Result);

            McubootImageInfo info = manager.ValidateImage(outputPath);
            Assert.IsTrue(info.IsValid);
            Assert.AreEqual((uint)HeaderSize, info.HeaderSize);
            Assert.AreEqual((uint)ImageSizeBytes, info.ImageSize);
            Assert.AreEqual("1.2.3.4", info.Version);

            Assert.IsTrue(McubootImageManager.TryGetImageHash(signedImage, out byte[] hash));
            Assert.IsTrue(hash.SequenceEqual(verification.Digest));
        }

        [TestMethod]
        public void SignImage_ImageExceedsSlot_ReturnsE10002()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            McubootImageManager manager = CreateManager(keyPath, slotSize: HeaderSize + ImageSizeBytes);
            Assert.AreEqual(ExitCodes.OK, manager.GenerateSigningKey(keyPath));

            Assert.AreEqual(ExitCodes.E10002, manager.SignImage(inputPath, outputPath, "1.0.0.0"));
            Assert.IsFalse(File.Exists(outputPath));
        }

        [TestMethod]
        [DataRow("not-a-version")]
        [DataRow("256.0.0.0")]
        public void SignImage_InvalidVersion_ReturnsE10002(string version)
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            McubootImageManager manager = CreateManager(keyPath);
            Assert.AreEqual(ExitCodes.OK, manager.GenerateSigningKey(keyPath));

            Assert.AreEqual(ExitCodes.E10002, manager.SignImage(inputPath, outputPath, version));
        }

        [TestMethod]
        public void SignImage_MissingKey_ReturnsE10002()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();

            Assert.AreEqual(ExitCodes.E10002, CreateManager(keyPath).SignImage(inputPath, outputPath, "1.0.0.0"));
        }

        [TestMethod]
        public void SignImage_NotAKey_ReturnsE10002()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            File.WriteAllText(keyPath, "this is not a key");

            Assert.AreEqual(ExitCodes.E10002, CreateManager(keyPath).SignImage(inputPath, outputPath, "1.0.0.0"));
        }

        [TestMethod]
        public void SignImage_RsaKey_IsRejected()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            using (SigningKey rsa = SigningKey.Generate(KeyType.Rsa2048))
            {
                File.WriteAllText(keyPath, rsa.ExportPrivateKeyPem());
            }

            using var output = new OutputWriterHelper();

            Assert.AreEqual(ExitCodes.E10002, CreateManager(keyPath).SignImage(inputPath, outputPath, "1.0.0.0"));
            StringAssert.Contains(output.Output, "Only ECDSA P-256 keys are supported");
        }

        [TestMethod]
        public void SignImage_EncryptedKey_IsRejected()
        {
            (string keyPath, string inputPath, string outputPath) = CreateFiles();
            using (var ecdsa = ECDsa.Create(ECCurve.NamedCurves.nistP256))
            {
                File.WriteAllText(
                    keyPath,
                    ecdsa.ExportEncryptedPkcs8PrivateKeyPem(
                        "test",
                        new PbeParameters(PbeEncryptionAlgorithm.Aes256Cbc, HashAlgorithmName.SHA256, 1000)));
            }

            using var output = new OutputWriterHelper();

            Assert.AreEqual(ExitCodes.E10002, CreateManager(keyPath).SignImage(inputPath, outputPath, "1.0.0.0"));
            StringAssert.Contains(output.Output, "Encrypted signing keys are not supported");
        }
    }
}
