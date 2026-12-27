using dnlib.DotNet;
using dnlib.DotNet.Emit;
using KeyAsio.Core.Memory.Configuration;
using KeyAsio.Sync.Models;
using KeyAsio.Sync.Sources;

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
        // Player records a map-time frame, then conditionally appends it to the
        // score's list. The next metadata field stores hit errors independently.
        // The extra input at time - 1 is appended before the normal frame.
        Check(0x1446, 0xB3, Code.Ldsfld, 0x04001C93);
        Check(0x1446, 0xB8, 1);
        Check(0x1446, 0xB9, Code.Sub);
        Check(0x1446, 0xC7, Code.Newobj, 0x060045EF);
        Check(0x1446, 0xD8, Code.Callvirt, 0x0A000840);
        Check(0x1446, 0xE8, 3);
        Check(0x1446, 0xEB, Code.Ldsfld, 0x04001C93);
        Check(0x1446, 0xF0, Code.Call, 0x060035F3);
        Check(0x1446, 0xFD, Code.Newobj, 0x060045EF);
        Check(0x1446, 0x105, Code.Ldsfld, 0x04001C93);
        Check(0x1446, 0x10B, Code.Ldfld, 0x04003109);
        Check(0x1446, 0x111, Code.Ldfld, 0x0400310A);
        Check(0x1446, 0x117, Code.Newobj, 0x060045EF);
        Check(0x1446, 0x1C3, Code.Ldsfld, 0x04000B54);
        Check(0x1446, 0x1C8, Code.Ldfld, 0x04000D8C);
        Check(0x1446, 0x1CE, Code.Callvirt, 0x0A000840);
        Check(0x143E, 0x2D, Code.Ldsfld, 0x04000B54);
        Check(0x143E, 0x32, Code.Ldfld, 0x04000D8D);
        Check(0x143E, 0x42, Code.Sub);
        Check(0x45EF, 0x08, Code.Stfld, 0x04002C69);
        Check(0x45EF, 0x0F, Code.Stfld, 0x04002C6A);
        Check(0x45EF, 0x17, Code.Stfld, 0x04002C71);
        Check(0x45EF, 0x1F, Code.Call, 0x060045F2);
        Check(0x45EF, 0x26, Code.Stfld, 0x04002C72);
        Check(0x45F2, 0x09, 5);
        Check(0x45F2, 0x2D, 10);
        Check(0x45F2, 0x15, 1);
        Check(0x45F2, 0x3A, 2);
        Check(0x45F2, 0x21, 4);
        Check(0x45F2, 0x46, 8);
        Check(0x13F6, 0x1D4, Code.Callvirt, 0x0A000846);
        Check(0x13F6, 0x1FC, Code.Callvirt, 0x0A000846);
        if (At(0x13F6, 0x1C4).Operand is not 256f || At(0x13F6, 0x1C9).Operand is not -500f ||
            At(0x13F6, 0x1EC).Operand is not 256f || At(0x13F6, 0x1F1).Operand is not -500f)
            throw new InvalidDataException("Unexpected skip markers.");
        Check(0x1113, 0x11CE, Code.Call, 0x0A00027C); // Math.Max
        Check(0x1113, 0x11D3, Code.Stfld, 0x04000D81);
        Check(0x1113, 0x11E9, Code.Conv_U2);
        Check(0x1113, 0x11EA, Code.Stfld, 0x04000D96);
        VerifyPlayerLayout(module, MemoryProfile.Parse(MemoryRules.Read()));
        Console.WriteLine("Verified mode, initialization, import, retry, signed clock, input, hit errors and x86 score layout.");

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

    private static void VerifyPlayerLayout(ModuleDefMD module, MemoryProfile profile)
    {
        var score = Layout(0x32C);
        var frame = Layout(0x980);
        CheckValue(0xD8C, "ReplayFrames", "int");
        CheckValue(0xD81, "MaxCombo", "int");
        CheckValue(0xD96, "Combo", "ushort");
        CheckValue(0xD91, "Score", "int", "ScoreBase");
        string[] counts = ["Hit100", "Hit300", "Hit50", "HitGeki", "HitKatu", "HitMiss"];
        for (uint i = 0; i < counts.Length; i++) CheckValue(0xD75 + i, counts[i], "ushort");
        if (score[0xD8D] != 0x38 || frame[0x2C69] != 4 || frame[0x2C6A] != 8 ||
            frame[0x2C71] != 12 || frame[0x2C72] != 16 || frame[0x2C6B] != 20 || frame[0x2C70] != 25)
            throw new InvalidDataException("Unexpected hit error list or input frame layout.");

        void CheckValue(uint rid, string name, string type, string pointer = "ComboBase")
        {
            if (!profile.Values.TryGetValue(name, out var value) || value.Base != pointer ||
                value.Offset != score[rid] || value.Type != type)
                throw new InvalidDataException($"Expected {name} at {pointer}+0x{score[rid]:X} ({type}). Check the active memory rules.");
        }

        // Model only the two auto-layout classes in this build on x86 desktop CLR.
        // Reference fields precede other four-byte slots. Keep declaration order
        // within each group. The method table pointer occupies four bytes.
        Dictionary<uint, int> Layout(uint rid)
        {
            var type = module.ResolveTypeDef(rid);
            if (type is not { IsAutoLayout: true, BaseType.FullName: "System.Object" })
                throw new InvalidDataException($"Unexpected type layout for {rid:X4}.");
            var offsets = new Dictionary<uint, int>();
            int next = 4;
            foreach (var field in type.Fields.Where(f => !f.IsStatic).OrderBy(f => Group(f.FieldType)))
            {
                int group = Group(field.FieldType);
                if (group == 5) break;
                offsets.Add(field.Rid, next);
                next += group switch { 0 => 8, 1 or 2 => 4, 3 => 2, _ => 1 };
            }
            return offsets;
        }

        static int Group(TypeSig field) => field.ElementType switch
        {
            ElementType.I8 or ElementType.R8 => 0,
            ElementType.Class or ElementType.String or ElementType.SZArray => 1,
            ElementType.GenericInst when !field.IsValueType => 1,
            ElementType.R4 or ElementType.I4 => 2,
            ElementType.ValueType when field.ToTypeDefOrRef() is TypeDef { IsEnum: true } e &&
                                       e.GetEnumUnderlyingType()?.ElementType == ElementType.I4 => 2,
            ElementType.U2 => 3,
            ElementType.Boolean => 4,
            // DateTime is the sole embedded struct and comes after the measured fields.
            ElementType.ValueType when field.FullName == "System.DateTime" => 5,
            _ => throw new InvalidDataException($"Unknown x86 field type {field.FullName}.")
        };
    }
}
