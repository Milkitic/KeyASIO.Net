using dnlib.DotNet;
using dnlib.DotNet.Emit;
using KeyAsio.Sync.Models;

namespace MemoryReadingTest;

/// <summary>Read-only checks against the locally inspected build. Never execute client code.</summary>
internal static class StableContract
{
    private static readonly Guid Build = new("97050900-6c34-40e9-605d-a12f782578c1");

    public static void Verify(string file)
    {
        using var module = ModuleDefMD.Load(file);
        Console.WriteLine($"Module MVID = {module.Mvid}");
        var modes = module.Find("osu.OsuModes", false)
            ?? throw new InvalidDataException("Missing osu.OsuModes.");
        string[] names =
        [
            "Menu", "Edit", "Play", "Exit", "SelectEdit", "SelectPlay", "SelectDrawings", "Rank",
            "Update", "Busy", "Unknown", "Lobby", "MatchSetup", "SelectMulti", "RankingVs", "OnlineSelection",
            "OptionsOffsetWizard", "RankingTagCoop", "RankingTeam", "BeatmapImport", "PackageUpdater",
            "Benchmark", "Tourney", "Charts"
        ];
        var values = modes.Fields.Where(f => f.IsLiteral).ToDictionary(
            f => f.Constant?.Value is int value ? value : throw new InvalidDataException("Invalid mode literal."),
            f => f.Name.String);
        for (int i = 0; i < names.Length; i++)
        {
            if (values.GetValueOrDefault(i) != names[i] || !Enum.IsDefined((OsuMemoryStatus)i))
                throw new InvalidDataException($"Unexpected stable mode {i}. Expected {names[i]}.");
            Console.WriteLine($"{i,2} {names[i],-20} {(OsuMemoryStatus)i}");
        }
        if (values.Count != names.Length || module.Mvid != Build)
            throw new InvalidDataException("Unverified build. Recheck mode writers before updating the IL anchors.");

        // Method and field tokens below are scoped to the MVID above, never process addresses.
        Check(0x3BAF, 0x91, 10);
        Check(0x3BAF, 0x93, Code.Stsfld, 0x040022C3);
        Check(0x3BF6, 0x63, Code.Ldsfld, 0x040022C3);
        Check(0x3BF6, 0x68, Code.Stsfld, 0x040022C6);
        Check(0x3BF6, 0x6D, Code.Ldsfld, 0x040022C2);
        Check(0x3BF6, 0x72, Code.Stsfld, 0x040022C3);
        Check(0x3BF6, 0x24E, Code.Ldsfld, 0x040022C3);
        if (At(0x3BF6, 0x255).Operand is not IList<Instruction> targets || targets.Count != names.Length ||
            targets[2].Offset != 0x2DD || targets[19].Offset != 0x4C6)
            throw new InvalidDataException("Unexpected mode dispatch.");
        Check(0x3BF6, 0x350, Code.Newobj, 0x060013D9);
        Check(0x3BF6, 0x4CB, Code.Newobj, 0x060020A6);
        Check(0x3BF6, 0x396, 19);
        Check(0x3BF6, 0x398, Code.Stsfld, 0x040022C3);
        Check(0x3BF6, 0x564, Code.Callvirt, 0x06001397);
        if (module.ResolveMethod(0x13E2) is not { IsVirtual: true, IsNewSlot: false } initialize ||
            initialize.Name != module.ResolveMethod(0x1397)?.Name ||
            initialize.DeclaringType != module.ResolveMethod(0x13D9)?.DeclaringType)
            throw new InvalidDataException("Unexpected player initialization override.");
        Check(0x13E2, 0x01, Code.Call, 0x06002027);
        Check(0x2027, 0x00, Code.Ldsfld, 0x040012AF);
        Check(0x13E2, 0x06, Code.Stfld, 0x04000B89);
        Check(0x13E2, 0x3CC, Code.Ldsfld, 0x04000DF6);
        Check(0x13E2, 0x540, Code.Ldsfld, 0x040022C6);
        Check(0x13E2, 0x545, 2);
        Check(0x13E2, 0x549, Code.Stsfld, 0x04000B06);
        Check(0x140E, 0x2E, Code.Call, 0x06001400);
        Check(0x1400, 0x15, Code.Stsfld, 0x04000B06);
        Check(0x140E, 0x33, 2);
        Check(0x140E, 0x35, Code.Call, 0x06003BF3);
        Check(0x140E, 0x49, 2);
        Check(0x140E, 0x4B, Code.Call, 0x06003BF3);
        Check(0x1414, 0x207, Code.Neg);
        Check(0x1414, 0x208, Code.Stsfld, 0x04001C93);
        Check(0x3176, 0x3BC, Code.Stsfld, 0x04001C93);
        Check(0x3176, 0x3C8, Code.Stsfld, 0x04001C93);
        Console.WriteLine("Verified mode switch, player initialization, import, retry and signed clock anchors.");

        Instruction At(uint method, uint offset) =>
            module.ResolveMethod(method)?.Body?.Instructions.SingleOrDefault(i => i.Offset == offset)
            ?? throw new InvalidDataException($"Missing MethodDef {method:X4} at IL_{offset:X4}.");

        void Check(uint method, uint offset, object expected, uint? token = null)
        {
            var instruction = At(method, offset);
            var matches = expected is int n
                ? instruction.IsLdcI4() && instruction.GetLdcI4Value() == n
                : instruction.OpCode.Code == (Code)expected;
            if (!matches || (token != null && (instruction.Operand as IMDTokenProvider)?.MDToken.Raw != token))
                throw new InvalidDataException($"Unexpected writer in MethodDef {method:X4} at IL_{offset:X4}.");
        }
    }
}
