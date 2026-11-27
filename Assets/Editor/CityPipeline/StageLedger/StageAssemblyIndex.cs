// StageAssemblyIndex.cs
// Loads Library/ScriptAssemblies with Cecil and indexes types, methods and overrides.
using System;
using System.Collections.Generic;
using System.IO;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    /// <summary>One Cecil read of the compiled script assemblies, shared by every stage hash.</summary>
    internal sealed class StageAssemblyIndex
    {
        private readonly InMemoryResolver _resolver = new InMemoryResolver();
        private readonly HashSet<string> _assemblyNames = new HashSet<string>(StringComparer.Ordinal);
        private readonly Dictionary<string, TypeDefinition> _types =
            new Dictionary<string, TypeDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, MethodDefinition> _methods =
            new Dictionary<string, MethodDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, FieldDefinition> _fields =
            new Dictionary<string, FieldDefinition>(StringComparer.Ordinal);
        private readonly Dictionary<string, List<MethodDefinition>> _overrides =
            new Dictionary<string, List<MethodDefinition>>(StringComparer.Ordinal);
        private Dictionary<string, List<MethodDefinition>> _delegateWriters;

        /// <summary>Serves loaded assemblies first and reads any other dll into memory, so no file stays open.</summary>
        private sealed class InMemoryResolver : BaseAssemblyResolver
        {
            private readonly Dictionary<string, AssemblyDefinition> _cache =
                new Dictionary<string, AssemblyDefinition>(StringComparer.Ordinal);

            public void Add(AssemblyDefinition assembly) => _cache[assembly.Name.Name] = assembly;

            public override AssemblyDefinition Resolve(AssemblyNameReference name)
            {
                if (_cache.TryGetValue(name.Name, out var cached))
                    return cached;
                AssemblyDefinition resolved = null;
                try
                {
                    resolved = Resolve(name, new ReaderParameters { AssemblyResolver = this, InMemory = true });
                }
                catch (AssemblyResolutionException)
                {
                    // BCL and engine dlls are not in ScriptAssemblies; null makes them hashed-by-name leaves.
                }

                _cache[name.Name] = resolved;
                return resolved;
            }
        }

        public StageAssemblyIndex(string assembliesFolder)
        {
            if (!Directory.Exists(assembliesFolder))
                throw new DirectoryNotFoundException(
                    "No compiled script assemblies at " + assembliesFolder + "; compile in Unity first.");

            _resolver.AddSearchDirectory(assembliesFolder);
            var files = Directory.GetFiles(assembliesFolder, "*.dll");
            for (var i = 0; i < files.Length; i++)
                Load(files[i]);

            foreach (var type in _types.Values)
                for (var i = 0; i < type.Methods.Count; i++)
                    IndexMethod(type.Methods[i]);
        }

        private void Load(string file)
        {
            try
            {
                var assembly = AssemblyDefinition.ReadAssembly(file, new ReaderParameters
                {
                    // InMemory: a held file handle would block Unity's next compile from replacing the dll.
                    // Deferred: Immediate decodes every attribute blob and needs BCL enums we cannot resolve.
                    ReadingMode = ReadingMode.Deferred,
                    InMemory = true,
                    AssemblyResolver = _resolver
                });
                _assemblyNames.Add(assembly.Name.Name);
                _resolver.Add(assembly);
                AddTypes(assembly.MainModule.Types);
            }
            catch (BadImageFormatException)
            {
                // A native or unrelated dll in the folder is not part of the managed closure.
            }
        }

        private void AddTypes(IEnumerable<TypeDefinition> types)
        {
            foreach (var type in types)
            {
                _types[Normalize(type.FullName)] = type;
                for (var i = 0; i < type.Methods.Count; i++)
                    _methods[type.Methods[i].FullName] = type.Methods[i];
                for (var i = 0; i < type.Fields.Count; i++)
                    _fields[type.Fields[i].FullName] = type.Fields[i];
                AddTypes(type.NestedTypes);
            }
        }

        public FieldDefinition ResolveField(string fullName) =>
            fullName != null && _fields.TryGetValue(fullName, out var field) ? field : null;

        public TypeDefinition FindType(Type type)
        {
            if (type == null)
                return null;
            var name = Normalize(type.FullName);
            return name != null && _types.TryGetValue(name, out var definition) ? definition : null;
        }

        public void EnqueueTypeMethods(TypeDefinition type, Queue<MethodDefinition> pending)
        {
            for (var i = 0; i < type.Methods.Count; i++)
                pending.Enqueue(type.Methods[i]);
            for (var i = 0; i < type.NestedTypes.Count; i++)
                EnqueueTypeMethods(type.NestedTypes[i], pending);
        }

        public MethodDefinition ResolveLoaded(MethodReference reference)
        {
            if (reference == null || !IsLoaded(reference.DeclaringType))
                return null;
            if (reference is MethodDefinition definition)
                return definition;
            if (_methods.TryGetValue(reference.FullName, out var exact))
                return exact;

            try
            {
                var resolved = reference.Resolve();
                return resolved != null && IsLoaded(resolved.DeclaringType) ? resolved : null;
            }
            catch (AssemblyResolutionException)
            {
                return null;
            }
        }

        public TypeDefinition ResolveType(TypeReference reference)
        {
            var element = GetElement(reference);
            if (element == null)
                return null;
            if (element is TypeDefinition definition)
                return definition;

            var name = Normalize(element.FullName);
            if (name != null && _types.TryGetValue(name, out var indexed))
                return indexed;
            if (!IsLoaded(element))
                return null;

            try
            {
                return element.Resolve();
            }
            catch (AssemblyResolutionException)
            {
                return null;
            }
        }

        public bool IsLoaded(TypeReference reference)
        {
            var element = GetElement(reference);
            var scope = element?.Scope;
            if (scope is AssemblyNameReference assembly)
                return _assemblyNames.Contains(assembly.Name);
            if (scope is ModuleDefinition module)
                return _assemblyNames.Contains(module.Assembly.Name.Name);
            return false;
        }

        /// <summary>Enqueues every method that assigns the static delegate hook, so its target is followed.</summary>
        // shortcut: property-setter/event-add hooks are reached only through the setter body; instance delegate fields are not followed.
        public void EnqueueDelegateWriters(FieldReference field, Queue<MethodDefinition> pending)
        {
            if (field == null || !IsDelegate(field))
                return;
            _delegateWriters ??= BuildDelegateWriters();
            if (!_delegateWriters.TryGetValue(field.FullName, out var writers))
                return;

            for (var i = 0; i < writers.Count; i++)
                pending.Enqueue(writers[i]);
        }

        private Dictionary<string, List<MethodDefinition>> BuildDelegateWriters()
        {
            var writers = new Dictionary<string, List<MethodDefinition>>(StringComparer.Ordinal);
            foreach (var method in _methods.Values)
            {
                if (!method.HasBody)
                    continue;
                var instructions = method.Body.Instructions;
                for (var i = 0; i < instructions.Count; i++)
                {
                    var instruction = instructions[i];
                    if (instruction.OpCode.Code != Code.Stsfld ||
                        !(instruction.Operand is FieldReference field))
                        continue;
                    if (IsDelegate(field))
                        AddDelegateWriter(writers, field.FullName, method);
                }
            }

            return writers;
        }

        private static void AddDelegateWriter(
            Dictionary<string, List<MethodDefinition>> writers,
            string fieldName,
            MethodDefinition method)
        {
            if (!writers.TryGetValue(fieldName, out var methods))
            {
                methods = new List<MethodDefinition>();
                writers.Add(fieldName, methods);
            }

            if (!methods.Contains(method))
                methods.Add(method);
        }

        private bool IsDelegate(FieldReference field)
        {
            var fieldType = field.FieldType?.GetElementType();
            var name = fieldType?.FullName;
            if (name != null && (name.StartsWith("System.Func", StringComparison.Ordinal) ||
                                 name.StartsWith("System.Action", StringComparison.Ordinal)))
                return true;

            var resolved = ResolveType(fieldType);
            return resolved?.BaseType != null &&
                   resolved.BaseType.FullName == "System.MulticastDelegate";
        }

        public MethodDefinition FindStaticConstructor(TypeDefinition type)
        {
            for (var i = 0; i < type.Methods.Count; i++)
            {
                var method = type.Methods[i];
                if (method.IsConstructor && method.IsStatic)
                    return method;
            }

            return null;
        }

        public void EnqueueOverrides(MethodDefinition method, Queue<MethodDefinition> pending)
        {
            if (method == null || !method.IsVirtual)
                return;
            if (!_overrides.TryGetValue(method.FullName, out var implementations))
                return;

            for (var i = 0; i < implementations.Count; i++)
                pending.Enqueue(implementations[i]);
        }

        private static TypeReference GetElement(TypeReference type) => type?.GetElementType();

        private static string Normalize(string fullName) => fullName?.Replace('+', '/');

        private void IndexMethod(MethodDefinition method)
        {
            if (!method.IsVirtual && !method.HasOverrides)
                return;

            for (var i = 0; i < method.Overrides.Count; i++)
            {
                var overridden = ResolveLoaded(method.Overrides[i]);
                if (overridden != null)
                    AddOverride(overridden.FullName, method);
            }

            IndexBaseOverrides(method);
            IndexInterfaceOverrides(method);
        }

        private void IndexBaseOverrides(MethodDefinition method)
        {
            var baseReference = method.DeclaringType.BaseType;
            while (baseReference != null)
            {
                var baseType = ResolveType(baseReference);
                if (baseType == null)
                    return;

                var match = FindSignature(baseType, method);
                if (match != null)
                    AddOverride(match.FullName, method);
                baseReference = baseType.BaseType;
            }
        }

        private void IndexInterfaceOverrides(MethodDefinition method)
        {
            var type = method.DeclaringType;
            while (type != null)
            {
                for (var i = 0; i < type.Interfaces.Count; i++)
                {
                    var contract = ResolveType(type.Interfaces[i].InterfaceType);
                    if (contract != null)
                        IndexInterfaceChain(contract, method);
                }

                type = ResolveType(type.BaseType);
            }
        }

        private void IndexInterfaceChain(TypeDefinition contract, MethodDefinition method)
        {
            var match = FindSignature(contract, method);
            if (match != null)
                AddOverride(match.FullName, method);

            for (var i = 0; i < contract.Interfaces.Count; i++)
            {
                var parent = ResolveType(contract.Interfaces[i].InterfaceType);
                if (parent != null)
                    IndexInterfaceChain(parent, method);
            }
        }

        private static MethodDefinition FindSignature(TypeDefinition type, MethodDefinition method)
        {
            MethodDefinition loose = null;
            for (var i = 0; i < type.Methods.Count; i++)
            {
                var candidate = type.Methods[i];
                if (!IsSignatureCandidate(candidate, method))
                    continue;
                if (ParametersMatch(candidate, method))
                    return candidate;
                loose ??= candidate;
            }

            return loose;
        }

        private static bool IsSignatureCandidate(MethodDefinition candidate, MethodDefinition method) =>
            !candidate.IsConstructor &&
            candidate.Name == method.Name &&
            candidate.GenericParameters.Count == method.GenericParameters.Count &&
            candidate.Parameters.Count == method.Parameters.Count;

        private static bool ParametersMatch(MethodDefinition candidate, MethodDefinition method)
        {
            for (var i = 0; i < candidate.Parameters.Count; i++)
            {
                if (candidate.Parameters[i].ParameterType.FullName !=
                    method.Parameters[i].ParameterType.FullName)
                    return false;
            }

            return true;
        }

        private void AddOverride(string baseName, MethodDefinition implementation)
        {
            if (string.IsNullOrEmpty(baseName))
                return;
            if (!_overrides.TryGetValue(baseName, out var implementations))
            {
                implementations = new List<MethodDefinition>();
                _overrides.Add(baseName, implementations);
            }

            if (!implementations.Contains(implementation))
                implementations.Add(implementation);
        }
    }
}
