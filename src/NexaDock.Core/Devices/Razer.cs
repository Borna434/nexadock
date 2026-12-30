namespace NexaDock.Core.Devices;

/// <summary>
/// Razer wireless mice over their USB receiver or cable. Requests and answers are 90-byte feature
/// reports (91 with the report id Windows puts first): status, transaction id, class, command,
/// arguments and a checksum. Only the two status reads are ever sent. Layout, product ids and
/// transaction ids as in the open-source OpenRazer driver.
/// </summary>
public static class Razer
{
    public const string VendorTag = "vid_1532";
    public const int ReportLength = 91;

    private const byte PowerClass = 0x07;
    public const byte Level = 0x80;
    public const byte ChargingState = 0x84;

    private const byte Busy = 0x01, Success = 0x02;

    /// <summary>Supported mice by USB product id, with the transaction id each one answers to.</summary>
    public static IReadOnlyDictionary<int, (string Name, byte Transaction)> Mice { get; } = new Dictionary<int, (string, byte)>
    {
        [0x001F] = ("Razer Naga Epic", 0xFF),
        [0x0024] = ("Razer Mamba", 0xFF),
        [0x0025] = ("Razer Mamba", 0xFF),
        [0x0032] = ("Razer Ouroboros", 0xFF),
        [0x003E] = ("Razer Naga Epic Chroma", 0xFF),
        [0x0045] = ("Razer Mamba", 0xFF),
        [0x005A] = ("Razer Lancehead", 0x3F),
        [0x0062] = ("Razer Atheris", 0x1F),
        [0x006F] = ("Razer Lancehead", 0x1F),
        [0x0070] = ("Razer Lancehead", 0x1F),
        [0x0072] = ("Razer Mamba", 0x3F),
        [0x0073] = ("Razer Mamba", 0x3F),
        [0x0077] = ("Razer Pro Click", 0x1F),
        [0x007A] = ("Razer Viper Ultimate", 0xFF),
        [0x007B] = ("Razer Viper Ultimate", 0xFF),
        [0x007C] = ("Razer DeathAdder V2 Pro", 0x3F),
        [0x007D] = ("Razer DeathAdder V2 Pro", 0x3F),
        [0x0080] = ("Razer Pro Click", 0x1F),
        [0x0083] = ("Razer Basilisk X HyperSpeed", 0xFF),
        [0x0086] = ("Razer Basilisk Ultimate", 0x1F),
        [0x0088] = ("Razer Basilisk Ultimate", 0x1F),
        [0x008F] = ("Razer Naga Pro", 0x1F),
        [0x0090] = ("Razer Naga Pro", 0x1F),
        [0x0094] = ("Razer Orochi V2", 0x1F),
        [0x009A] = ("Razer Pro Click Mini", 0x1F),
        [0x009C] = ("Razer DeathAdder V2 X HyperSpeed", 0x1F),
        [0x009E] = ("Razer Viper Mini SE", 0x1F),
        [0x009F] = ("Razer Viper Mini SE", 0x1F),
        [0x00A5] = ("Razer Viper V2 Pro", 0x1F),
        [0x00A6] = ("Razer Viper V2 Pro", 0x1F),
        [0x00A7] = ("Razer Naga V2 Pro", 0x1F),
        [0x00A8] = ("Razer Naga V2 Pro", 0x1F),
        [0x00AA] = ("Razer Basilisk V3 Pro", 0x1F),
        [0x00AB] = ("Razer Basilisk V3 Pro", 0x1F),
        [0x00AF] = ("Razer Cobra Pro", 0x1F),
        [0x00B0] = ("Razer Cobra Pro", 0x1F),
        [0x00B4] = ("Razer Naga V2 HyperSpeed", 0x1F),
        [0x00B6] = ("Razer DeathAdder V3 Pro", 0x1F),
        [0x00B7] = ("Razer DeathAdder V3 Pro", 0x1F),
        [0x00B8] = ("Razer Viper V3 HyperSpeed", 0x1F),
        [0x00B9] = ("Razer Basilisk V3 X HyperSpeed", 0x1F),
        [0x00BE] = ("Razer DeathAdder V4 Pro", 0x1F),
        [0x00BF] = ("Razer DeathAdder V4 Pro", 0x1F),
        [0x00C0] = ("Razer Viper V3 Pro", 0x1F),
        [0x00C1] = ("Razer Viper V3 Pro", 0x1F),
        [0x00C2] = ("Razer DeathAdder V3 Pro", 0x1F),
        [0x00C3] = ("Razer DeathAdder V3 Pro", 0x1F),
        [0x00C4] = ("Razer DeathAdder V3 HyperSpeed", 0x1F),
        [0x00C5] = ("Razer DeathAdder V3 HyperSpeed", 0x1F),
        [0x00C7] = ("Razer Pro Click V2 Vertical", 0x1F),
        [0x00C8] = ("Razer Pro Click V2 Vertical", 0x1F),
        [0x00CC] = ("Razer Basilisk V3 Pro 35K", 0x1F),
        [0x00CD] = ("Razer Basilisk V3 Pro 35K", 0x1F),
        [0x00D0] = ("Razer Pro Click V2", 0x1F),
        [0x00D1] = ("Razer Pro Click V2", 0x1F),
        [0x00D3] = ("Razer Basilisk Mobile", 0x1F),
        [0x00D4] = ("Razer Basilisk Mobile", 0x1F),
        [0x00D6] = ("Razer Basilisk V3 Pro 35K", 0x1F),
        [0x00D7] = ("Razer Basilisk V3 Pro 35K", 0x1F),
        [0x00DA] = ("Razer Cobra HyperSpeed", 0x1F),
        [0x00DB] = ("Razer Cobra HyperSpeed", 0x1F),
        [0x00DE] = ("Razer Viper V3 Pro SE", 0x1F),
        [0x00DF] = ("Razer Viper V3 Pro SE", 0x1F),
        [0x00E0] = ("Razer Orochi V2", 0x1F),
        [0x00E5] = ("Razer Viper V4 Pro", 0x1F),
        [0x00E6] = ("Razer Viper V4 Pro", 0x1F),
    };

    public static byte[] Request(byte transaction, byte command)
    {
        var r = new byte[ReportLength];
        r[2] = transaction;
        r[6] = 2; // size of the arguments
        r[7] = PowerClass;
        r[8] = command;
        r[89] = Checksum(r);
        return r;
    }

    /// <summary>XOR of everything between the transaction header and the checksum itself.</summary>
    public static byte Checksum(ReadOnlySpan<byte> report)
    {
        byte x = 0;
        for (var i = 3; i < 89; i++)
        {
            x ^= report[i];
        }

        return x;
    }

    /// <summary>True: the answer. Null: not ready yet, ask again. False: refused, or the mouse is out of reach.</summary>
    public static bool? IsAnswer(ReadOnlySpan<byte> reply, byte command)
    {
        if (reply.Length < ReportLength || reply[7] != PowerClass || reply[8] != command || reply[1] is 0 or Busy)
        {
            return null;
        }

        return reply[1] == Success && Checksum(reply) == reply[89];
    }

    /// <summary>The battery; a level of 0 is what a receiver answers for a mouse it cannot reach.</summary>
    public static PeripheralBattery? Parse(string name, ReadOnlySpan<byte> level, ReadOnlySpan<byte> charging)
    {
        if (level.Length < ReportLength || level[10] == 0)
        {
            return null;
        }

        return new PeripheralBattery(name, PeripheralKind.Mouse, (int)Math.Round(level[10] * 100 / 255.0),
            charging.Length >= ReportLength && charging[10] == 1, IsEstimate: false);
    }
}
