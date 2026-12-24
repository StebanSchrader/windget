using System.Runtime.InteropServices;

namespace Windget.Kit;

/// <summary>Batterie d'une manette Xbox sans fil. Windows n'en donne que quatre paliers.</summary>
static class XboxBattery
{
    /// <summary>-1 si elle est inconnue, ou s'il y a plusieurs manettes : on ne saurait pas laquelle est laquelle.</summary>
    public static int Read()
    {
        var found = -1;
        for (uint i = 0; i < 4; i++)
        {
            if (XInputGetBatteryInformation(i, 0, out var b) != 0 || b.Type is not (2 or 3)) continue; // Piles ou batterie.
            if (found >= 0) return -1;
            found = b.Level switch { 0 => 10, 1 => 40, 2 => 70, _ => 100 };
        }
        return found;
    }

    struct Information { public byte Type, Level; }
    [DllImport("xinput1_4.dll")] static extern int XInputGetBatteryInformation(uint user, byte device, out Information information);
}
