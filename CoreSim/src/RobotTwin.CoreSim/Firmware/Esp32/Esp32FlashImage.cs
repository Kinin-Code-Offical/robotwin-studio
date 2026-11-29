using System;
using System.IO;

namespace RobotTwin.CoreSim.Firmware.Esp32
{
    /// <summary>
    /// [esp32hw] An ESP32's whole flash as esptool writes it at 0x0: the second-stage bootloader at 0x1000, the partition
    /// table at 0x8000, the OTA data at 0xE000 (boot_app0.bin: boot the first app), the application at 0x10000, erased
    /// (0xFF) elsewhere. The 3.x core writes this image itself (sketch.ino.merged.bin); a 2.x core (Bluepad32's) leaves the
    /// pieces, and the emulator needs the whole: the firmware's flash driver probes the chip and reads the partition table
    /// (its NVS partition, where Bluetooth keys are kept) from it.
    /// </summary>
    public static class Esp32FlashImage
    {
        public const int BootloaderOffset = 0x1000, PartitionsOffset = 0x8000, OtaDataOffset = 0xE000, AppOffset = 0x10000;

        public static byte[] Compose(byte[] bootloader, byte[] partitions, byte[]? otaData, byte[] app, int size = Xtensa.Esp32Soc.FlashSize)
        {
            if (AppOffset + app.Length > size) throw new ArgumentException("Uygulama flaşa sığmıyor.", nameof(app));
            var image = new byte[size];
            for (int i = 0; i < image.Length; i++) image[i] = 0xFF;
            Array.Copy(bootloader, 0, image, BootloaderOffset, Math.Min(bootloader.Length, PartitionsOffset - BootloaderOffset));
            Array.Copy(partitions, 0, image, PartitionsOffset, Math.Min(partitions.Length, OtaDataOffset - PartitionsOffset));
            if (otaData != null) Array.Copy(otaData, 0, image, OtaDataOffset, Math.Min(otaData.Length, AppOffset - OtaDataOffset));
            Array.Copy(app, 0, image, AppOffset, app.Length);
            return image;
        }

        /// <summary>
        /// The image from a build's outputs beside its ELF (name.ino.bootloader.bin, .partitions.bin, .bin) and the core's
        /// boot_app0.bin (given, or beside them); null when a piece is missing.
        /// </summary>
        public static byte[]? FromBuild(string elfPath, string? bootApp0 = null)
        {
            string stem = Path.Combine(Path.GetDirectoryName(elfPath) ?? string.Empty, Path.GetFileNameWithoutExtension(elfPath));
            string boot = stem + ".bootloader.bin", table = stem + ".partitions.bin", app = stem + ".bin";
            if (!File.Exists(boot) || !File.Exists(table) || !File.Exists(app)) return null;
            bootApp0 ??= Path.Combine(Path.GetDirectoryName(elfPath) ?? string.Empty, "boot_app0.bin");
            return Compose(File.ReadAllBytes(boot), File.ReadAllBytes(table), File.Exists(bootApp0) ? File.ReadAllBytes(bootApp0) : null, File.ReadAllBytes(app));
        }
    }
}
