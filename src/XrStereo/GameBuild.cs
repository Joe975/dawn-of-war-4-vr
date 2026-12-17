namespace DawnOfWar4Vr.XrStereo;

internal static class GameBuild
{
    internal const string Previous = "B207BC3D2974673C90D6D12F69EECC310EF4C9FD88C36DBB0EEF98857EF5306F";
    internal const string Current = "37250E6AB3F7E018E91D6149849B85EAFCDF2FB7DAD0A7F4199DC35F47C197C2";
    internal const string CurrentPlayer = "AA11FBCB54E6ED49034ACB92FC219B0F23E91BE62C782B313C9723FEF122B4BD";
    internal const string PreviousPlayer = "077E9567AE9FA6A6311B1EA301D494E3E25CD54F28E20C30E7F104929001CF2C";
    internal const string CurrentMetadata = "874B0AD5CC923F1DB143932F6152421BEF237F4C11C36BF9936BE70ADBE1026F";
    internal const string Dec18 = "0D9BB04EAFC04D13FD4D30C9CCD1EA6B1A33DAD3E3CDCAE10D43EB1BAA45E900";
    internal const string Dec18Player = "90A1AAE2A57BED4CE67B1FE20FC104EC83E186EB9FAACF683CA2D5FE881B7B41";
    internal const string Dec18Metadata = "9DB7270776849A089EF1C9C2FCF5A26EC57801D689A6DF975E75ED756194B2D0";
    internal static bool SupportsSquads(int build) => build is 27288060 or 27447005;
    internal static int Identify(string assembly, string player, string metadata) =>
        (assembly, player, metadata) switch
        {
            (Dec18, Dec18Player, Dec18Metadata) => 27447005,
            (Current, CurrentPlayer, CurrentMetadata) => 27288060,
            (Previous, PreviousPlayer, not CurrentMetadata and not Dec18Metadata) => 27209568,
            _ => 0
        };
}
