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

/// <summary>Battery level from the status byte. The controllers only report steps of 10%.</summary>
public readonly record struct Battery(BatteryState State, int Percent)
{
    public static readonly Battery Unknown = new(BatteryState.Unknown, 0);

    /// <summary>DualShock 4. Low half: level 0 to 10, or 11 for full and above that a fault while the cable is in. Bit 4: cable.</summary>
    public static Battery FromDualShock4(byte status)
    {
        int level = status & 0x0F;
        var step = new Battery(BatteryState.Discharging, Math.Min(level * 10 + 5, 100));
        if ((status & 0x10) == 0) return step;
        return level switch
        {
            <= 10 => step with { State = BatteryState.Charging },
            11 => new Battery(BatteryState.Full, 100),
            _ => new Battery(BatteryState.Fault, 0),
        };
    }

    /// <summary>DualSense. Low half: level 0 to 10. High half: charging state.</summary>
    public static Battery FromDualSense(byte status)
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
