using Microsoft.Win32;
using WinSense.Core.Input;
using WinSense.Service.Controllers;
using WinSense.Service.Windows;

namespace WinSense.Service.Tests;

public class DeviceTests
{
    const string Hid = "{4d1e55b2-f16f-11cf-88cb-001111000030}", BluetoothHid = "{00001124-0000-1000-8000-00805f9b34fb}";

    [Theory]
    [InlineData(@"\\?\hid#vid_054c&pid_0ce6&mi_03#8&2a1b&0&0000#" + Hid, PadModel.DualSense)]
    [InlineData(@"\\?\HID#VID_054C&PID_0DF2&MI_03#8&2a1b&0&0000#" + Hid, PadModel.DualSenseEdge)]
    [InlineData(@"\\?\hid#vid_054c&pid_05c4#7&2a1b&0&0000#" + Hid, PadModel.DualShock4)]
    [InlineData(@"\\?\hid#vid_054c&pid_09cc&mi_03#8&10ce6&0&0000#" + Hid, PadModel.DualShock4)]
    [InlineData(@"\\?\hid#" + BluetoothHid + "_vid&0002054c_pid&0ce6#8&2a1b&0&0000#" + Hid, PadModel.DualSense)]
    [InlineData(@"\\?\hid#" + BluetoothHid + "_vid&0002054c_pid&09cc#8&2a1b&0&0000#" + Hid, PadModel.DualShock4)]
    [InlineData(@"\\?\hid#vid_054c&pid_0ba0&mi_03#8&2a1b&0&0000#" + Hid, null)] // the wireless adapter
    [InlineData(@"\\?\hid#vid_045e&pid_028e&ig_00#8&2a1b&0&0000#" + Hid, null)] // our own virtual controller
    [InlineData(@"\\?\hid#vid_046d&pid_05c4#8&2a1b&0&0000#" + Hid, null)]
    [InlineData("054c", null), InlineData("054c pid", null), InlineData("", null)]
    public void Controllers_are_recognised_by_their_path(string path, PadModel? model) => Assert.Equal(model, HidPadSource.Identify(path));

    [Fact]
    public void Controllers_made_by_other_programs_are_told_apart()
    {
        Assert.True(HidPadSource.IsVirtual([@"USB\VID_054C&PID_05C4\1&79F5D87&0&01", @"ROOT\SYSTEM\0001", @"HTREE\ROOT\0"]));
        Assert.False(HidPadSource.IsVirtual([@"USB\VID_054C&PID_09CC&MI_03\7&1&0&3", @"USB\VID_054C&PID_09CC\6&1&0&2", @"USB\ROOT_HUB30\5&1&0&0", @"PCI\VEN_8086"]));
        Assert.False(HidPadSource.IsVirtual([@"BTHENUM\{00001124-0000-1000-8000-00805F9B34FB}_VID&0002054C_PID&09CC\8&1", @"BTH\MS_BTHBRB\7&1", @"USB\VID_8087"]));
        Assert.False(HidPadSource.IsVirtual([]));
        Assert.Empty(Native.FindParents(@"\\?\hid#nothing#like#this"));
        Assert.Empty(Native.FindParents("#"));
    }

    [Fact]
    public void Usb_addresses_match_the_bluetooth_ones()
    {
        byte[] pairing = [0x09, 0xF6, 0xE5, 0xD4, 0xC3, 0xB2, 0xA1, 0x08, 0x25];
        Assert.Equal(0xA1B2C3D4E5F6ul, HidPadSource.UsbAddress(pairing));
        Assert.True(BluetoothPower.TryParseAddress("a1b2c3d4e5f6", out ulong address));
        Assert.Equal(0xA1B2C3D4E5F6ul, address);
        Assert.Equal(0ul, HidPadSource.UsbAddress([]));
    }

    [Fact]
    public void The_battery_level_is_stored_with_the_right_device_and_removed_again()
    {
        if (!TestPc.IsWine) Assert.Skip("This makes up a device, which only Wine allows without side effects.");
        const ulong mine = 0xA1B2C3D4E5F6, other = 0xA1B2C3D4E5F7;
        foreach (string device in new[] { $"DEV_{mine:X12}", $"DEV_{other:X12}", "{0000110B-0000-1000-8000-00805F9B34FB}_VID&0002054C" })
            using (RegistryKey key = Registry.LocalMachine.CreateSubKey($@"SYSTEM\CurrentControlSet\Enum\BTHENUM\{device}\8&1&0&1"))
                key.SetValue("ClassGUID", "{e0cbf06c-cd8b-4647-bb8a-263b43f0f974}");
        try
        {
            Assert.Null(BluetoothBattery.Read(mine));
            foreach (int percent in new[] { 75, 5, 100 })
            {
                Assert.True(BluetoothBattery.Write(new(mine, null), percent));
                Assert.Equal(percent, BluetoothBattery.Read(mine));
            }
            Assert.Null(BluetoothBattery.Read(other));
            Assert.True(BluetoothBattery.Write(new(mine, null), null));
            Assert.Null(BluetoothBattery.Read(mine));
        }
        finally { Registry.LocalMachine.DeleteSubKeyTree(@"SYSTEM\CurrentControlSet\Enum\BTHENUM", false); }
    }

    [Fact]
    public void A_device_windows_does_not_know_is_no_problem()
    {
        Assert.False(BluetoothBattery.Write(new(0x010203040506, @"USB\VID_054C&PID_0CE6\NONE"), 50));
        var log = new FakeLog();
        var reporter = new BatteryReporter((_, _) => throw new InvalidOperationException(), log);
        for (int i = 1; i < 5; i++)
        {
            reporter.Update(new Dictionary<BatteryPlace, int> { [new(1, null)] = i * 10 });
            Assert.True(reporter.Finish(3000));
        }
        Assert.Single(log.Lines, l => l.Contains("couldn't be passed on")); // told once, not every time
    }

    [Fact]
    public void On_a_cable_the_level_is_also_stored_with_the_usb_device()
    {
        const string usb = @"USB\VID_054C&PID_0CE6\5&1&0&7", tree = @"SYSTEM\CurrentControlSet\Enum\USB\VID_054C&PID_0CE6";
        Assert.Equal(usb, HidPadSource.FindUsbDevice([@"USB\VID_054C&PID_0CE6&MI_03\6&1&0&3", usb, @"USB\VID_05E3&PID_0610\4&1", @"USB\ROOT_HUB30\5&1&0&0"]));
        Assert.Null(HidPadSource.FindUsbDevice([@"BTHENUM\DEV_1\2"]));
        if (!TestPc.IsWine) Assert.Skip("This makes up a device, which only Wine allows without side effects.");
        using (RegistryKey key = Registry.LocalMachine.CreateSubKey(tree + @"\5&1&0&7")) key.SetValue("ClassGUID", "{36fc9e60-c465-11cf-8056-444553540000}");
        try
        {
            Assert.True(BluetoothBattery.Write(new BatteryPlace(0x010203040506, usb), 45));
            Assert.Equal(45, BluetoothBattery.Read("USB", usb));
            Assert.True(BluetoothBattery.Write(new BatteryPlace(0, usb), null));
            Assert.Null(BluetoothBattery.Read("USB", usb));
        }
        finally { Registry.LocalMachine.DeleteSubKeyTree(tree, false); }
    }
}
