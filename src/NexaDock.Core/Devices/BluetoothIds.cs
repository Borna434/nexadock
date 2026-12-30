namespace NexaDock.Core.Devices;

/// <summary>Pure parts of reading Bluetooth devices from Windows: addresses and kinds.</summary>
public static class BluetoothIds
{
    /// <summary>The device address in an id such as "Bluetooth#Bluetooth00:11:22:33:44:55-66:77:88:99:aa:bb", without colons.</summary>
    public static string? Address(string deviceId)
    {
        var i = deviceId.LastIndexOf('-');
        var address = i < 0 ? string.Empty : deviceId[(i + 1)..].Replace(":", string.Empty);
        return address.Length == 12 && address.All(char.IsAsciiHexDigit) ? address : null;
    }

    /// <summary>Class of Device: major class in bits 8–12; for peripherals, keyboard and pointer in bits 6–7 and the type in 2–5.</summary>
    public static PeripheralKind KindFromClass(uint classOfDevice)
    {
        var type = (classOfDevice >> 2) & 0xF;
        return ((classOfDevice >> 8) & 0x1F) switch
        {
            4 => PeripheralKind.Headset, // audio
            5 when type is 1 or 2 => PeripheralKind.Controller, // joystick, gamepad
            5 when (classOfDevice & 0x40) != 0 => PeripheralKind.Keyboard,
            5 when (classOfDevice & 0x80) != 0 => PeripheralKind.Mouse,
            _ => PeripheralKind.Other,
        };
    }

    /// <summary>Low Energy appearance; category 15 is human interface devices.</summary>
    public static PeripheralKind KindFromAppearance(ushort category, ushort subCategory) => (category, subCategory) switch
    {
        (15, 1) => PeripheralKind.Keyboard,
        (15, 2) => PeripheralKind.Mouse,
        (15, 3 or 4) => PeripheralKind.Controller,
        (33 or 34 or 37, _) => PeripheralKind.Headset, // audio sink, audio source, wearable audio
        _ => PeripheralKind.Other,
    };
}

/// <summary>XInput battery information; the level has four steps, so the percentage is an estimate.</summary>
public static class XboxController
{
    private const byte Alkaline = 2, NiMh = 3;

    /// <returns>Null for a controller on a cable, or when the type or level is unknown.</returns>
    public static PeripheralBattery? Parse(int number, byte type, byte level)
    {
        if (type is not (Alkaline or NiMh) || level > 3)
        {
            return null;
        }

        var percent = level switch { 0 => 5, 1 => 30, 2 => 65, _ => 100 };
        return new PeripheralBattery(number == 1 ? "Xbox controller" : $"Xbox controller {number}", PeripheralKind.Controller, percent,
            IsCharging: false, IsEstimate: true, DropWhenSilent: true);
    }
}
