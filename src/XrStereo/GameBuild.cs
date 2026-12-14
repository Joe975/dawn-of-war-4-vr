namespace DawnOfWar4Vr.XrStereo;

internal static class GameBuild
{
    internal const string Previous = "B207BC3D2974673C90D6D12F69EECC310EF4C9FD88C36DBB0EEF98857EF5306F";
    internal const string Current = "37250E6AB3F7E018E91D6149849B85EAFCDF2FB7DAD0A7F4199DC35F47C197C2";
    internal const string CurrentPlayer = "AA11FBCB54E6ED49034ACB92FC219B0F23E91BE62C782B313C9723FEF122B4BD";
    internal const string PreviousPlayer = "077E9567AE9FA6A6311B1EA301D494E3E25CD54F28E20C30E7F104929001CF2C";
    internal const string CurrentMetadata = "874B0AD5CC923F1DB143932F6152421BEF237F4C11C36BF9936BE70ADBE1026F";
    internal static int Identify(string assembly, string player, string metadata) =>
        (assembly, player, metadata) switch
        {
            (Current, CurrentPlayer, CurrentMetadata) => 27288060,
            (Previous, PreviousPlayer, not CurrentMetadata) => 27209568,
            _ => 0
        };
}
