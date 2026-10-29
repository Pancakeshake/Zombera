using System;
using Mono.Cecil;
using Mono.Cecil.Cil;

internal static class PatchUnitEvent
{
    private static int Main(string[] args)
    {
        if (args.Length != 2)
        {
            Console.Error.WriteLine("usage: PatchUnitEvent <source.dll> <dest.dll>");
            return 2;
        }

        var resolver = new DefaultAssemblyResolver();
        resolver.AddSearchDirectory(@"C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed\UnityEngine");
        resolver.AddSearchDirectory(@"C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\Managed");
        resolver.AddSearchDirectory(@"C:\Program Files\Unity\Hub\Editor\6000.3.10f1-x86_64\Editor\Data\UnityReferenceAssemblies\unity-4.8-api");
        resolver.AddSearchDirectory(@"A:\Zombera\tools\hud-squad-filter\_build\refs\ScriptAssemblies");
        resolver.AddSearchDirectory(@"A:\Zombera\tools\hud-squad-filter\_build\refs\patched");

        var assembly = AssemblyDefinition.ReadAssembly(args[0], new ReaderParameters { AssemblyResolver = resolver });
        var module = assembly.MainModule;
        var unit = module.GetType("Zombera.Characters.Unit");
        if (unit == null)
        {
            Console.Error.WriteLine("Zombera.Characters.Unit not found in " + args[0]);
            return 3;
        }

        if (unit.Events.Count > 0)
        {
            Console.Error.WriteLine("Unit already exposes events; refusing to patch twice.");
            return 4;
        }

        var actionType = new TypeReference("System", "Action`1", module, module.TypeSystem.CoreLibrary);
        var unitType = module.ImportReference(unit);
        var actionOfUnit = new GenericInstanceType(actionType);
        actionOfUnit.GenericArguments.Add(unitType);

        var evt = new EventDefinition("RoleChanged", EventAttributes.None, actionOfUnit);

        var add = new MethodDefinition("add_RoleChanged",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        add.Parameters.Add(new ParameterDefinition(actionOfUnit));
        add.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));

        var remove = new MethodDefinition("remove_RoleChanged",
            MethodAttributes.Public | MethodAttributes.Static | MethodAttributes.SpecialName | MethodAttributes.HideBySig,
            module.TypeSystem.Void);
        remove.Parameters.Add(new ParameterDefinition(actionOfUnit));
        remove.Body.Instructions.Add(Instruction.Create(OpCodes.Ret));

        evt.AddMethod = add;
        evt.RemoveMethod = remove;
        unit.Events.Add(evt);
        unit.Methods.Add(add);
        unit.Methods.Add(remove);

        assembly.Write(args[1]);
        Console.WriteLine("patched " + args[1]);
        return 0;
    }
}
