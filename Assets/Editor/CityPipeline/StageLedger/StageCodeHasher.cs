// StageCodeHasher.cs
// Hashes the IL closure of one World Builder stage class with Mono.Cecil.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Zombera.World.CityPipeline.WorldBuilder;

namespace Zombera.World.CityPipeline.WorldBuilder.StageLedger
{
    /// <summary>Stable code fingerprint of a stage and every local method it reaches.</summary>
    public sealed class StageCodeFingerprint
    {
        public ulong Hash { get; }
        public int ClosureMethods { get; }
        public Dictionary<string, ulong> Methods { get; }

        public StageCodeFingerprint(ulong hash, Dictionary<string, ulong> methods)        {
            Hash = hash;
            ClosureMethods = methods.Count;
            Methods = methods;
        }
    }

    /// <summary>Walks stage IL and hashes names plus opcodes, never metadata tokens.</summary>
    public sealed class StageCodeHasher
    {
        private readonly StageAssemblyIndex _index;

        public StageCodeHasher(string assembliesFolder)
        {
            _index = new StageAssemblyIndex(assembliesFolder);
        }

        public StageCodeFingerprint Hash(Type stageType)
        {
            if (stageType == null)
                throw new ArgumentNullException(nameof(stageType));

            var definition = _index.FindType(stageType);
            if (definition == null)
                throw new InvalidOperationException(
                    "No compiled type for " + stageType.FullName + " in Library/ScriptAssemblies.");

            var methods = new Dictionary<string, ulong>(StringComparer.Ordinal);
            var pending = new Queue<MethodDefinition>();
            _index.EnqueueTypeMethods(definition, pending);
            while (pending.Count > 0)
                Visit(pending.Dequeue(), methods, pending);

            return new StageCodeFingerprint(HashClosure(methods), methods);
        }

        private void Visit(
            MethodDefinition method,
            Dictionary<string, ulong> methods,
            Queue<MethodDefinition> pending)
        {
            if (methods.ContainsKey(method.FullName))
                return;
            methods.Add(method.FullName, HashMethod(method));
            if (!method.HasBody)
                return;

            var instructions = method.Body.Instructions;
            for (var i = 0; i < instructions.Count; i++)
            {
                var instruction = instructions[i];
                var code = instruction.OpCode.Code;
                if (IsFollowedCall(code))
                    EnqueueMethod(instruction.Operand, pending);
                EnqueueFieldOwner(instruction.Operand, pending);
                if (code == Code.Ldsfld && instruction.Operand is FieldReference field)
                    _index.EnqueueDelegateWriters(field, pending);
            }
        }

        private static bool IsFollowedCall(Code code) =>
            code == Code.Call || code == Code.Callvirt || code == Code.Newobj ||
            code == Code.Ldftn || code == Code.Ldvirtftn;

        private void EnqueueMethod(object operand, Queue<MethodDefinition> pending)
        {
            if (!(operand is MethodReference reference))
                return;

            var definition = _index.ResolveLoaded(reference);
            if (definition == null)
                return;

            pending.Enqueue(definition);
            _index.EnqueueOverrides(definition, pending);
        }

        private void EnqueueFieldOwner(object operand, Queue<MethodDefinition> pending)
        {
            if (!(operand is FieldReference reference))
                return;

            var declaringType = _index.ResolveType(reference.DeclaringType);
            if (declaringType == null)
                return;

            var staticConstructor = _index.FindStaticConstructor(declaringType);
            if (staticConstructor != null)
                pending.Enqueue(staticConstructor);
        }

        private static ulong HashMethod(MethodDefinition method)
        {
            var hasher = new StableHash64();
            hasher.Append(method.FullName);
            if (!method.HasBody)
                return hasher.Finalize();

            var instructions = method.Body.Instructions;
            for (var i = 0; i < instructions.Count; i++)
            {
                var instruction = instructions[i];
                hasher.Append(instruction.OpCode.Code.ToString());
                hasher.Append(FormatOperand(instruction.Operand));
            }

            return hasher.Finalize();
        }

        private static ulong HashClosure(Dictionary<string, ulong> methods)
        {
            var names = new List<string>(methods.Keys);
            names.Sort(StringComparer.Ordinal);

            var hasher = new StableHash64();
            for (var i = 0; i < names.Count; i++)
            {
                hasher.Append(names[i]);
                hasher.Append(methods[names[i]]);
            }

            return hasher.Finalize();
        }

        private static string FormatOperand(object operand)
        {
            if (operand == null)
                return string.Empty;
            if (operand is Instruction target)
                return "IL_" + target.Offset.ToString(CultureInfo.InvariantCulture);
            if (operand is Instruction[] targets)
                return FormatTargets(targets);
            if (operand is MethodReference method)
                return method.FullName;
            if (operand is FieldReference field)
                return field.FullName;
            if (operand is TypeReference type)
                return type.FullName;
            if (operand is VariableDefinition variable)
                return "V" + variable.Index.ToString(CultureInfo.InvariantCulture);
            if (operand is ParameterDefinition parameter)
                return "P" + parameter.Index.ToString(CultureInfo.InvariantCulture);
            if (operand is string text)
                return text;
            if (operand is IFormattable formattable)
                return formattable.ToString(null, CultureInfo.InvariantCulture);
            return operand.ToString();
        }

        private static string FormatTargets(Instruction[] targets)
        {
            var builder = new StringBuilder();
            for (var i = 0; i < targets.Length; i++)
            {
                if (i > 0)
                    builder.Append(',');
                builder.Append(targets[i] != null
                    ? targets[i].Offset.ToString(CultureInfo.InvariantCulture)
                    : "?");
            }

            return builder.ToString();
        }
    }
}
