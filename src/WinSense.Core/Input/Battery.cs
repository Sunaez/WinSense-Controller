namespace WinSense.Core.Input;

public enum BatteryState
{
    /// <summary>Not reported, which is normal for the basic Bluetooth report.</summary>
    Unknown,
    Discharging,
    Charging,
    Full,
    /// <summary>The controller reported a voltage, temperature or charging fault.</summary>
    Fault,
}

/// <summary>Battery level from the status byte. The controller only reports steps of 10%.</summary>
public readonly record struct Battery(BatteryState State, int Percent)
{
    public static readonly Battery Unknown = new(BatteryState.Unknown, 0);

    /// <summary>Low half: level 0 to 10. High half: charging state.</summary>
    public static Battery FromStatusByte(byte status)
    {
        int percent = Math.Min((status & 0x0F) * 10 + 5, 100);
        return (status >> 4) switch
        {
            0x0 => new Battery(BatteryState.Discharging, percent),
            0x1 => new Battery(BatteryState.Charging, percent),
            0x2 => new Battery(BatteryState.Full, 100),
            0xA or 0xB or 0xF => new Battery(BatteryState.Fault, 0),
            _ => Unknown,
        };
    }
}
