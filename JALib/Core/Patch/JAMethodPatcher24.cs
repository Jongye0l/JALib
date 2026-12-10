using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Reflection.Emit;
using System.Threading;
using HarmonyLib;
using JALib.Tools;

namespace JALib.Core.Patch;

partial class JAMethodPatcher {

	internal static void LoadAddPrePostMethod24(Harmony harmony) {
		Assembly assembly = typeof(Harmony).Assembly;
		Type methodCreatorType = assembly.GetType("HarmonyLib.MethodCreator");
		harmony.CreateReversePatcher(methodCreatorType.Method("AddPrefixes"), new HarmonyMethod(((Delegate) CallAddPrefixes24).Method)).Patch();
		harmony.CreateReversePatcher(methodCreatorType.Method("AddPostfixes"), new HarmonyMethod(((Delegate) CallAddPostfixes24).Method)).Patch();
		harmony.Patch(assembly.GetType("HarmonyLib.MethodCreatorTools").Method("EmitCallParameter"), transpiler: new HarmonyMethod(((Delegate) EmitCallParameterFix24).Method));
	}

	private static void CallAddPrefixes24(object instance) => throw new NotImplementedException();

	private static bool CallAddPostfixes24(object instance, bool passthroughPatches) => throw new NotImplementedException();

	internal static (MethodInfo, Dictionary<int, CodeInstruction>) CreateReplacement24(JAMethodPatcher patcher) {
		_ = Transpiler(null, null);
		throw new NotImplementedException();

		IEnumerable<CodeInstruction> Transpiler(IEnumerable<CodeInstruction> instructions, ILGenerator generator) {
			Assembly harmonyAssembly = typeof(Harmony).Assembly;
			Type methodCreator = harmonyAssembly.GetType("HarmonyLib.MethodCreator");
			Type methodCreatorConfig = harmonyAssembly.GetType("HarmonyLib.MethodCreatorConfig");
			Type methodCopier = harmonyAssembly.GetType("HarmonyLib.MethodCopier");
			Type faultBlockRewriter = harmonyAssembly.GetType("HarmonyLib.FaultBlockRewriter");

			FieldInfo configOriginal = SimpleReflect.Field(methodCreatorConfig, "original");
			FieldInfo configIl = SimpleReflect.Field(methodCreatorConfig, "il");
			FieldInfo configResultVar = SimpleReflect.Field(methodCreatorConfig, "resultVariable");
			FieldInfo configInstructions = SimpleReflect.Field(methodCreatorConfig, "instructions");

			FieldInfo replace = SimpleReflect.Field(typeof(JAMethodPatcher), nameof(replace));
			FieldInfo removes = SimpleReflect.Field(typeof(JAMethodPatcher), nameof(removes));
			FieldInfo customReverse = SimpleReflect.Field(typeof(JAMethodPatcher), nameof(customReverse));
			FieldInfo parameterMap = SimpleReflect.Field(typeof(JAMethodPatcher), nameof(_parameterMap));

			CodeInstruction[] codes = instructions.ToArray();
			object hasReturnCodeOperand = null;
			for(int i = 3; i < codes.Length; i++) {
				if(codes[i].opcode == OpCodes.Callvirt && codes[i].operand is MethodInfo { Name: "Finalize" } mFinalize && mFinalize.DeclaringType == methodCopier &&
				   (codes[i - 3].opcode == OpCodes.Ldloca_S || codes[i - 3].opcode == OpCodes.Ldloca)) {
					hasReturnCodeOperand = codes[i - 3].operand;
					break;
				}
			}

			LocalBuilder creator = generator.DeclareLocal(methodCreator);
			LocalBuilder config = generator.DeclareLocal(methodCreatorConfig);
			LocalBuilder gotoFinishLabel = generator.DeclareLocal(typeof(Label?));
			LocalBuilder gotoPostfixLabel = generator.DeclareLocal(typeof(Label?));
			LocalBuilder overrideRetVar = generator.DeclareLocal(typeof(LocalBuilder));
			LocalBuilder overrideRetLabel = generator.DeclareLocal(typeof(Label?));
			LocalBuilder tempMethod = generator.DeclareLocal(typeof(MethodBase));
			LocalBuilder tempIl = generator.DeclareLocal(typeof(ILGenerator));
			Label removeLabel = generator.DefineLabel();

			// ---- create code C# ----
			// MethodCreator creator = (MethodCreator) this.originalPatcher;
			// MethodCreatorConfig config = creator.config;
			// AddOverride24(this, config.il, config.original, config.instructions, config.resultVariable, true, ref gotoFinishLabel, ref overrideRetVar, ref overrideRetLabel);
			List<CodeInstruction> list = [
				new(OpCodes.Ldarg_0),
				new(OpCodes.Ldfld, SimpleReflect.Field(typeof(JAMethodPatcher), nameof(originalPatcher))),
				new(OpCodes.Dup),
				new(OpCodes.Stloc, creator),
				new(OpCodes.Ldfld, SimpleReflect.Field(methodCreator, "config")),
				new(OpCodes.Stloc, config),
				new(OpCodes.Ldarg_0),
				new(OpCodes.Ldloc, config),
				new(OpCodes.Ldfld, configIl),
				new(OpCodes.Ldloc, config),
				new(OpCodes.Ldfld, configOriginal),
				new(OpCodes.Ldloc, config),
				new(OpCodes.Ldfld, configInstructions),
				new(OpCodes.Ldloc, config),
				new(OpCodes.Ldfld, configResultVar),
				new(OpCodes.Ldc_I4_1),
				new(OpCodes.Ldloca, gotoFinishLabel),
				new(OpCodes.Ldloca, overrideRetVar),
				new(OpCodes.Ldloca, overrideRetLabel),
				new(OpCodes.Call, ((Delegate) AddOverride24).Method)
			];

			bool handledFirstAddPostfixes = false;
			bool wrappedFinalize = false;
			using IEnumerator<CodeInstruction> enumerator = ((IEnumerable<CodeInstruction>) codes).GetEnumerator();
			while(enumerator.MoveNext()) {
				CodeInstruction raw = enumerator.Current;
				CodeInstruction code = raw.opcode == OpCodes.Ldarg_0
					? new CodeInstruction(OpCodes.Ldloc, creator).WithLabels(raw.labels).WithBlocks(raw.blocks)
					: raw;

				// ---- original code C# ----
				// config.originalVariables = this.DeclareOriginalLocalVariables(config.MethodBase);
				// ---- replace code C# ----
				// config.originalVariables = this.removes.Length != 0
				//     ? Array.Empty<LocalBuilder>()
				//     : creator.DeclareOriginalLocalVariables(this.replace ?? config.MethodBase);
				if(code.opcode == OpCodes.Call && code.operand is MethodInfo { Name: "DeclareOriginalLocalVariables" }) {
					Label notRemoved = generator.DefineLabel();
					Label useOrigMember = generator.DefineLabel();
					Label callDeclare = generator.DefineLabel();
					Label doneDeclare = generator.DefineLabel();
					list.AddRange([
						new CodeInstruction(OpCodes.Ldarg_0).WithLabels(code.labels).WithBlocks(code.blocks),
						new CodeInstruction(OpCodes.Ldfld, removes),
						new CodeInstruction(OpCodes.Ldlen),
						new CodeInstruction(OpCodes.Brfalse, notRemoved),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Call, typeof(Array).Method("Empty").MakeGenericMethod(typeof(LocalBuilder))),
						new CodeInstruction(OpCodes.Br, doneDeclare),
						new CodeInstruction(OpCodes.Ldarg_0).WithLabels(notRemoved),
						new CodeInstruction(OpCodes.Ldfld, replace),
						new CodeInstruction(OpCodes.Dup),
						new CodeInstruction(OpCodes.Brfalse, useOrigMember),
						new CodeInstruction(OpCodes.Stloc, tempMethod),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Ldloc, tempMethod),
						new CodeInstruction(OpCodes.Br, callDeclare),
						new CodeInstruction(OpCodes.Pop).WithLabels(useOrigMember),
						new CodeInstruction(code.opcode, code.operand).WithLabels(callDeclare),
						new CodeInstruction(OpCodes.Nop).WithLabels(doneDeclare)
					]);
					continue;
				}

				// ---- original code C# ----
				// this.AddPrefixes();
				// ---- replace code C# ----
				// AddPrefixes24(creator, config.prefixes, config.instructions, this);
				// if(this.removes.Length != 0) {
				//     hasReturnCode = true;
				//     goto removeLabel;
				// }
				if(code.opcode == OpCodes.Call && code.operand is MethodInfo { Name: "AddPrefixes" }) {
					Label notRemoved = generator.DefineLabel();
					list.AddRange([
						new CodeInstruction(OpCodes.Ldloc, config).WithLabels(code.labels).WithBlocks(code.blocks),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCreatorConfig, "prefixes")),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configInstructions),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Call, ((Delegate) AddPrefixes24).Method),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, removes),
						new CodeInstruction(OpCodes.Ldlen),
						new CodeInstruction(OpCodes.Brfalse, notRemoved),
						new CodeInstruction(OpCodes.Ldc_I4_1),
						new CodeInstruction(OpCodes.Stloc, hasReturnCodeOperand),
						new CodeInstruction(OpCodes.Br, removeLabel),
						new CodeInstruction(OpCodes.Nop).WithLabels(notRemoved)
					]);
					continue;
				}

				// ---- original code C# ----
				// MethodCopier copier = new MethodCopier(config);
				// ---- replace code C# ----
				// AddOverride24(this, config.il, config.original, config.instructions, config.resultVariable, false, ref gotoPostfixLabel, ref overrideRetVar, ref overrideRetLabel);
				// MethodCopier copier;
				// if(this.replace != null) {
				//     copier = new MethodCopier(this.replace, config.il, config.originalVariables);
				//     copier.reader.SetDebugging(config.debug);
				// } else {
				//     copier = new MethodCopier(config);
				// }
				if(code.opcode == OpCodes.Newobj && code.operand is ConstructorInfo ctor && ctor.DeclaringType == methodCopier) {
					Label useOrigCopier = generator.DefineLabel();
					Label doneCopier = generator.DefineLabel();
					list.AddRange([
						new CodeInstruction(OpCodes.Ldarg_0).WithLabels(code.labels).WithBlocks(code.blocks),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configIl),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configOriginal),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configInstructions),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configResultVar),
						new CodeInstruction(OpCodes.Ldc_I4_0),
						new CodeInstruction(OpCodes.Ldloca, gotoPostfixLabel),
						new CodeInstruction(OpCodes.Ldloca, overrideRetVar),
						new CodeInstruction(OpCodes.Ldloca, overrideRetLabel),
						new CodeInstruction(OpCodes.Call, ((Delegate) AddOverride24).Method),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, replace),
						new CodeInstruction(OpCodes.Brfalse, useOrigCopier),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, replace),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configIl),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCreatorConfig, "originalVariables")),
						new CodeInstruction(OpCodes.Newobj, methodCopier.Constructor(typeof(MethodBase), typeof(ILGenerator), typeof(LocalBuilder[]))),
						new CodeInstruction(OpCodes.Dup),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCopier, "reader")),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCreatorConfig, "debug")),
						new CodeInstruction(OpCodes.Callvirt, harmonyAssembly.GetType("HarmonyLib.MethodBodyReader").Method("SetDebugging", typeof(bool))),
						new CodeInstruction(OpCodes.Br, doneCopier),
						new CodeInstruction(code.opcode, code.operand).WithLabels(useOrigCopier),
						new CodeInstruction(OpCodes.Nop).WithLabels(doneCopier)
					]);
					continue;
				}

				// ---- original code C# ----
				// List<Label> endLabels = new List<Label>();
				// List<CodeInstruction> replacement = copier.Finalize(true, out hasReturnCode, out methodEndsInDeadCode, endLabels);
				// ---- replace code C# ----
				// List<Label> endLabels = new List<Label>();
				// List<CodeInstruction> replacement;
				// if(this.replace != null || this.customReverse) {
				//     bool locking = false;
				//     try {
				//         Monitor.Enter(_parameterMap, ref locking);
				//         SetupParameter(this.replace ?? config.original, config.source ?? config.original, this.customReverse);
				//         replacement = copier.Finalize(true, out hasReturnCode, out methodEndsInDeadCode, endLabels);
				//     } finally {
				//         if(locking) Monitor.Exit(_parameterMap);
				//     }
				// } else {
				//     replacement = copier.Finalize(true, out hasReturnCode, out methodEndsInDeadCode, endLabels);
				// }
				if(!wrappedFinalize && code.opcode == OpCodes.Newobj && code.operand is ConstructorInfo lblCtor && lblCtor.DeclaringType == typeof(List<Label>)) {
					wrappedFinalize = true;
					list.Add(code);
					if(enumerator.MoveNext()) list.Add(enumerator.Current); // stloc endLabels

					List<CodeInstruction> finalizeIns = [];
					while(enumerator.MoveNext()) {
						CodeInstruction cur = enumerator.Current;
						if(cur.opcode == OpCodes.Ldarg_0) cur = new CodeInstruction(OpCodes.Ldloc, creator).WithLabels(cur.labels).WithBlocks(cur.blocks);
						finalizeIns.Add(cur);
						if(cur.opcode == OpCodes.Callvirt && cur.operand is MethodInfo { Name: "Finalize" } fm && fm.DeclaringType == methodCopier) {
							if(enumerator.MoveNext()) finalizeIns.Add(enumerator.Current); // stloc replacement
							break;
						}
					}

					LocalBuilder locking = generator.DeclareLocal(typeof(bool));
					Label notNullLabel = generator.DefineLabel();
					Label notIf = generator.DefineLabel();
					Label replaceIsSet = generator.DefineLabel();
					Label sourceIsSet = generator.DefineLabel();
					Label tryLeave = generator.DefineLabel();
					Label lockFail = generator.DefineLabel();
					Label after = generator.DefineLabel();

					list.AddRange([
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, replace),
						new CodeInstruction(OpCodes.Brtrue, notNullLabel),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, customReverse),
						new CodeInstruction(OpCodes.Brfalse, notIf),
						new CodeInstruction(OpCodes.Ldc_I4_0).WithLabels(notNullLabel),
						new CodeInstruction(OpCodes.Stloc, locking),
						new CodeInstruction(OpCodes.Ldsfld, parameterMap).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock)),
						new CodeInstruction(OpCodes.Ldloca, locking),
						new CodeInstruction(OpCodes.Call, typeof(Monitor).Method("Enter", typeof(object), typeof(bool).MakeByRefType())),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldfld, replace),
						new CodeInstruction(OpCodes.Dup),
						new CodeInstruction(OpCodes.Brtrue, replaceIsSet),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configOriginal),
						new CodeInstruction(OpCodes.Ldloc, config).WithLabels(replaceIsSet),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCreatorConfig, "source")),
						new CodeInstruction(OpCodes.Dup),
						new CodeInstruction(OpCodes.Brtrue, sourceIsSet),
						new CodeInstruction(OpCodes.Pop),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configOriginal),
						new CodeInstruction(OpCodes.Ldarg_0).WithLabels(sourceIsSet),
						new CodeInstruction(OpCodes.Ldfld, customReverse),
						new CodeInstruction(OpCodes.Call, ((Delegate) SetupParameter).Method)
					]);
					list.AddRange(finalizeIns);
					list.AddRange([
						new CodeInstruction(OpCodes.Leave, tryLeave),
						new CodeInstruction(OpCodes.Ldloc, locking).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginFinallyBlock)),
						new CodeInstruction(OpCodes.Brfalse, lockFail),
						new CodeInstruction(OpCodes.Ldsfld, parameterMap),
						new CodeInstruction(OpCodes.Call, typeof(Monitor).Method("Exit", typeof(object))),
						new CodeInstruction(OpCodes.Endfinally).WithLabels(lockFail).WithBlocks(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock)),
						new CodeInstruction(OpCodes.Br, after).WithLabels(tryLeave)
					]);
					List<CodeInstruction> clonedFinalize = finalizeIns.Select(ins => ins.Clone()).ToList();
					clonedFinalize[0].labels.Add(notIf);
					list.AddRange(clonedFinalize);
					list.Add(new CodeInstruction(OpCodes.Nop).WithLabels(after));
					continue;
				}

				// ---- original code C# ----
				// _ = this.AddPostfixes(false);
				// ...
				// bool needsToStorePassthroughResult = this.AddPostfixes(true);
				// ---- replace code C# ----
				// removeLabel:
				// AfterOriginalBody24(config.instructions, ref gotoPostfixLabel);
				// _ = AddPostfixes24(creator, false, config.postfixes, config.instructions, config.resultVariable, this);
				// ...
				// bool needsToStorePassthroughResult = AddPostfixes24(creator, true, config.postfixes, config.instructions, config.resultVariable, this);
				if(code.opcode == OpCodes.Call && code.operand is MethodInfo { Name: "AddPostfixes" }) {
					if(!handledFirstAddPostfixes) {
						handledFirstAddPostfixes = true;
						int insertIdx = list.Count - 2;
						List<Label> existingLabels = [ .. list[insertIdx].labels ];
						list[insertIdx].labels.Clear();
						existingLabels.Add(removeLabel);
						list.InsertRange(insertIdx, [
							new CodeInstruction(OpCodes.Ldloc, config).WithLabels(existingLabels),
							new CodeInstruction(OpCodes.Ldfld, configInstructions),
							new CodeInstruction(OpCodes.Ldloca, gotoPostfixLabel),
							new CodeInstruction(OpCodes.Call, ((Delegate) AfterOriginalBody24).Method)
						]);
					}
					list.AddRange([
						new CodeInstruction(OpCodes.Ldloc, config).WithLabels(code.labels).WithBlocks(code.blocks),
						new CodeInstruction(OpCodes.Ldfld, SimpleReflect.Field(methodCreatorConfig, "postfixes")),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configInstructions),
						new CodeInstruction(OpCodes.Ldloc, config),
						new CodeInstruction(OpCodes.Ldfld, configResultVar),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Call, ((Delegate) AddPostfixes24).Method)
					]);
					continue;
				}

				// ---- original code C# ----
				// config.instructions = FaultBlockRewriter.Rewrite(config.instructions, config.il);
				// ---- replace code C# ----
				// config.instructions = FaultBlockRewriter.Rewrite(
				//     FinishInstructions24(config.instructions, this, ref gotoFinishLabel, ref overrideRetVar, ref overrideRetLabel),
				//     config.il);
				if(code.opcode == OpCodes.Call && code.operand is MethodInfo { Name: "Rewrite" } rw && rw.DeclaringType == faultBlockRewriter) {
					list.AddRange([
						new CodeInstruction(OpCodes.Stloc, tempIl).WithLabels(code.labels).WithBlocks(code.blocks),
						new CodeInstruction(OpCodes.Ldarg_0),
						new CodeInstruction(OpCodes.Ldloca, gotoFinishLabel),
						new CodeInstruction(OpCodes.Ldloca, overrideRetVar),
						new CodeInstruction(OpCodes.Ldloca, overrideRetLabel),
						new CodeInstruction(OpCodes.Call, ((Delegate) FinishInstructions24).Method),
						new CodeInstruction(OpCodes.Ldloc, tempIl),
						new CodeInstruction(code.opcode, code.operand)
					]);
					continue;
				}

				list.Add(code);
			}

			return list;
		}
	}

	private static void AfterOriginalBody24(List<CodeInstruction> instructions, ref Label? gotoPostfixLabel) {
		if(!gotoPostfixLabel.HasValue) return;
		instructions.Add(new CodeInstruction(OpCodes.Nop).WithLabels(gotoPostfixLabel.Value));
	}

	private static List<CodeInstruction> FinishInstructions24(List<CodeInstruction> instructions, JAMethodPatcher patcher,
															  ref Label? gotoFinishLabel, ref LocalBuilder overrideRetVar, ref Label? overrideRetLabel) {
		if(gotoFinishLabel.HasValue || patcher.removes.Length != 0) {
			if(instructions.Count > 0 && instructions[^1].opcode == OpCodes.Ret) {
				if(gotoFinishLabel.HasValue) instructions[^1].labels.Add(gotoFinishLabel.Value);
			} else {
				CodeInstruction ret = new(OpCodes.Ret);
				if(gotoFinishLabel.HasValue) ret.labels.Add(gotoFinishLabel.Value);
				instructions.Add(ret);
			}
		}
		if(overrideRetLabel.HasValue && overrideRetVar != null) {
			if(instructions.Count == 0 || instructions[^1].opcode != OpCodes.Ret) instructions.Add(new CodeInstruction(OpCodes.Ret));
			instructions.AddRange([
				new CodeInstruction(OpCodes.Ldloc, overrideRetVar).WithLabels(overrideRetLabel.Value),
				new CodeInstruction(OpCodes.Ret)
			]);
		}
		return instructions;
	}

	private static void AddPrefixes24(object creator, List<MethodInfo> configPrefixes, List<CodeInstruction> instructions, JAMethodPatcher patcher) {
		List<MethodInfo> saved = new(configPrefixes);
		configPrefixes.Clear();
		configPrefixes.Add(null);
		try {
			foreach(HarmonyLib.Patch patch in patcher.prefixes) {
				configPrefixes[0] = patch.PatchMethod;
				int startIdx = instructions.Count;
				CallAddPrefixes24(creator);
				if(patch is not TriedPatchData triedPatch) continue;

				bool hasSkip = instructions.Count > startIdx + 2 &&
							   instructions[startIdx].opcode == OpCodes.Ldloc &&
							   instructions[startIdx + 1].opcode == OpCodes.Brfalse &&
							   instructions[^1].opcode == OpCodes.Nop &&
							   instructions[^1].labels.Count > 0;
				int tryStart = hasSkip ? startIdx + 2 : startIdx;
				int tryEnd = hasSkip ? instructions.Count - 1 : instructions.Count;
				if(tryEnd <= tryStart) continue;

				instructions[tryStart].blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
				instructions.InsertRange(tryEnd, [
					new CodeInstruction(OpCodes.Ldsfld, triedPatch.Mod.staticField).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginCatchBlock)),
					new CodeInstruction(OpCodes.Ldstr, patch.owner),
					new CodeInstruction(OpCodes.Ldc_I4_0),
					new CodeInstruction(OpCodes.Call, ((Delegate) JAMod.LogPatchException).Method).WithBlocks(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock))
				]);
			}
		} finally {
			configPrefixes.Clear();
			configPrefixes.AddRange(saved);
		}
	}

	private static bool AddPostfixes24(object creator, bool passthroughPatches, List<MethodInfo> configPostfixes,
									   List<CodeInstruction> instructions, LocalBuilder resultVariable, JAMethodPatcher patcher) {
		List<MethodInfo> saved = new(configPostfixes);
		configPostfixes.Clear();
		configPostfixes.Add(null);
		bool result = false;
		try {
			foreach(HarmonyLib.Patch patch in patcher.postfixes) {
				if(passthroughPatches != (patch.PatchMethod.ReturnType != typeof(void))) continue;
				configPostfixes[0] = patch.PatchMethod;
				int startIdx = instructions.Count;
				if(CallAddPostfixes24(creator, passthroughPatches)) result = true;
				if(patch is not TriedPatchData triedPatch || instructions.Count <= startIdx) continue;

				if(passthroughPatches && resultVariable != null) {
					instructions.InsertRange(startIdx, [
						new CodeInstruction(OpCodes.Stloc, resultVariable),
						new CodeInstruction(OpCodes.Ldloc, resultVariable).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock))
					]);
					instructions.AddRange([
						new CodeInstruction(OpCodes.Stloc, resultVariable),
						new CodeInstruction(OpCodes.Ldsfld, triedPatch.Mod.staticField).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginCatchBlock)),
						new CodeInstruction(OpCodes.Ldstr, patch.owner),
						new CodeInstruction(OpCodes.Ldc_I4_1),
						new CodeInstruction(OpCodes.Call, ((Delegate) JAMod.LogPatchException).Method).WithBlocks(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock)),
						new CodeInstruction(OpCodes.Ldloc, resultVariable)
					]);
				} else {
					instructions[startIdx].blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
					instructions.AddRange([
						new CodeInstruction(OpCodes.Ldsfld, triedPatch.Mod.staticField).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginCatchBlock)),
						new CodeInstruction(OpCodes.Ldstr, patch.owner),
						new CodeInstruction(OpCodes.Ldc_I4_1),
						new CodeInstruction(OpCodes.Call, ((Delegate) JAMod.LogPatchException).Method).WithBlocks(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock))
					]);
				}
			}
		} finally {
			configPostfixes.Clear();
			configPostfixes.AddRange(saved);
		}
		return result;
	}

	private static void AddOverride24(JAMethodPatcher patcher, ILGenerator il, MethodBase original, List<CodeInstruction> instructions,
									  LocalBuilder resultVariable, bool ignore, ref Label? label, ref LocalBuilder overrideRetVar, ref Label? overrideRetLabel) {
		foreach(OverridePatchData patch in patcher.overridePatches) {
			if(patch.IgnoreBasePatch != ignore) continue;
			Label endLabel = il.DefineLabel();

			CodeInstruction first = new(OpCodes.Ldarg_0);
			if(patch.TryCatch) first.blocks.Add(new ExceptionBlock(ExceptionBlockType.BeginExceptionBlock));
			instructions.Add(first);
			instructions.Add(new CodeInstruction(OpCodes.Isinst, patch.TargetType));
			instructions.Add(new CodeInstruction(OpCodes.Brfalse, endLabel));
			instructions.Add(new CodeInstruction(OpCodes.Ldarg_0));

			foreach(ParameterInfo parameter in patch.PatchMethod.GetParameters()) {
				ParameterInfo originalParameter = original.GetParameters().FirstOrDefault(p => p.Name == parameter.Name);
				if(originalParameter == null && parameter.Name.StartsWith("__") && int.TryParse(parameter.Name[2..], out int i)) originalParameter = original.GetParameters()[i];
				if(originalParameter != null) instructions.Add(GetParameterInstruction(originalParameter.Position + (original.IsStatic ? 0 : 1), false, false));
				else if(parameter.Name.StartsWith("___")) {
					FieldInfo field = patch.TargetType.GetField(parameter.Name[3..]);
					if((object) field == null) throw new Exception("Field Not Found: " + parameter.Name);
					if(field.IsStatic) instructions.Add(new CodeInstruction(parameter.ParameterType.IsByRef ? OpCodes.Ldsflda : OpCodes.Ldsfld, field));
					else {
						instructions.Add(new CodeInstruction(OpCodes.Ldarg_0));
						instructions.Add(new CodeInstruction(parameter.ParameterType.IsByRef ? OpCodes.Ldflda : OpCodes.Ldfld, field));
					}
				} else instructions.Add(new CodeInstruction(OpCodes.Ldnull));
			}

			instructions.Add(new CodeInstruction(OpCodes.Call, patch.PatchMethod));
			if(patch.TryCatch) {
				if(patch.PatchMethod.ReturnType != typeof(void)) {
					if(ignore) {
						overrideRetVar ??= il.DeclareLocal(patch.PatchMethod.ReturnType);
						overrideRetLabel ??= il.DefineLabel();
						instructions.Add(new CodeInstruction(OpCodes.Stloc, overrideRetVar));
						instructions.Add(new CodeInstruction(OpCodes.Leave, overrideRetLabel.Value));
					} else {
						if(resultVariable != null) instructions.Add(new CodeInstruction(OpCodes.Stloc, resultVariable));
						label ??= il.DefineLabel();
						instructions.Add(new CodeInstruction(OpCodes.Leave, label.Value));
					}
				} else {
					label ??= il.DefineLabel();
					instructions.Add(new CodeInstruction(OpCodes.Leave, label.Value));
				}
			} else {
				if(!ignore && patch.PatchMethod.ReturnType != typeof(void) && resultVariable != null) instructions.Add(new CodeInstruction(OpCodes.Stloc, resultVariable));
				label ??= il.DefineLabel();
				instructions.Add(new CodeInstruction(OpCodes.Br, label.Value));
			}
			instructions.Add(new CodeInstruction(OpCodes.Nop).WithLabels(endLabel));

			if(patch.TryCatch) {
				instructions.AddRange([
					new CodeInstruction(OpCodes.Ldsfld, patch.Mod.staticField).WithBlocks(new ExceptionBlock(ExceptionBlockType.BeginCatchBlock)),
					new CodeInstruction(OpCodes.Ldstr, patch.ID),
					new CodeInstruction(OpCodes.Ldc_I4_2),
					new CodeInstruction(OpCodes.Call, ((Delegate) JAMod.LogPatchException).Method).WithBlocks(new ExceptionBlock(ExceptionBlockType.EndExceptionBlock))
				]);
			}
		}
	}

	internal static IEnumerable<CodeInstruction> EmitCallParameterFix24(IEnumerable<CodeInstruction> instructions, ILGenerator generator) {
		Type methodCreatorConfigType = typeof(Harmony).Assembly.GetType("HarmonyLib.MethodCreatorConfig");
		FieldInfo configOriginalField = SimpleReflect.Field(methodCreatorConfigType, "original");
		FieldInfo configSourceField = SimpleReflect.Field(methodCreatorConfigType, "source");

		LocalBuilder realOriginal = generator.DeclareLocal(typeof(MethodBase));
		LocalBuilder source = generator.DeclareLocal(typeof(MethodBase));
		LocalBuilder instanceId = generator.DeclareLocal(typeof(int));
		List<CodeInstruction> list = [ ];

		bool replacedOriginal = false;
		bool patchedIsStatic = false;
		int isStaticLocalIdx = -1;
		int isStaticLoads = 0;

		CodeInstruction[] codes = instructions.ToArray();
		for(int i = 0; i < codes.Length; i++) {
			CodeInstruction code = codes[i];
			// ---- original code C# ----
			// MethodBase original = creator.config.original;
			// ---- replace code C# ----
			// MethodBase realOriginal = creator.config.original;
			// MethodBase source = creator.config.source;
			// int instanceId = GetInstanceIndex(source, realOriginal);
			// MethodBase original = SelectMethod24(source, realOriginal);
			if(!replacedOriginal && code.opcode == OpCodes.Ldfld && code.operand is FieldInfo field && field == configOriginalField) {
				replacedOriginal = true;
				list.AddRange([
					new CodeInstruction(OpCodes.Dup).WithLabels(code.labels).WithBlocks(code.blocks),
					new CodeInstruction(OpCodes.Ldfld, configOriginalField),
					new CodeInstruction(OpCodes.Stloc, realOriginal),
					new CodeInstruction(OpCodes.Ldfld, configSourceField),
					new CodeInstruction(OpCodes.Stloc, source),
					new CodeInstruction(OpCodes.Ldloc, source),
					new CodeInstruction(OpCodes.Ldloc, realOriginal),
					new CodeInstruction(OpCodes.Call, ((Delegate) GetInstanceIndex).Method),
					new CodeInstruction(OpCodes.Stloc, instanceId),
					new CodeInstruction(OpCodes.Ldloc, source),
					new CodeInstruction(OpCodes.Ldloc, realOriginal),
					new CodeInstruction(OpCodes.Call, ((Delegate) SelectMethod24).Method)
				]);
				continue;
			}

			if(isStaticLocalIdx == -1 && code.operand is MethodInfo { Name: "get_IsStatic" } && i + 1 < codes.Length) {
				int idx = GetLocalIndex(codes[i + 1], isStore: true);
				if(idx >= 0) isStaticLocalIdx = idx;
			}

			// ---- original code C# ----
			// if (originalIsStatic) { ... Ldnull ... } else { ... Ldarg_0 / Ldarga ... }
			// ---- replace code C# ----
			// if (originalIsStatic || instanceId == -1) { ... Ldnull ... } else { ... Ldarg_0 / Ldarga ... }
			if(!patchedIsStatic && isStaticLocalIdx >= 0 && GetLocalIndex(code, isStore: false) == isStaticLocalIdx && ++isStaticLoads == 2 &&
			   i + 1 < codes.Length && (codes[i + 1].opcode == OpCodes.Brfalse_S || codes[i + 1].opcode == OpCodes.Brfalse)) {
				patchedIsStatic = true;
				Label ldnullLabel = generator.DefineLabel();
				list.AddRange([
					code,
					new CodeInstruction(OpCodes.Brtrue, ldnullLabel),
					new CodeInstruction(OpCodes.Ldloc, instanceId),
					new CodeInstruction(OpCodes.Ldc_I4_M1),
					new CodeInstruction(OpCodes.Ceq),
					codes[++i],
					new CodeInstruction(OpCodes.Nop).WithLabels(ldnullLabel)
				]);
				continue;
			}

			// ---- original code C# ----
			// return codes;
			// ---- replace code C# ----
			// return RemapReverseArgs24(codes, source, realOriginal, instanceId);
			if(code.opcode == OpCodes.Ret) {
				list.AddRange([
					new CodeInstruction(OpCodes.Ldloc, source).WithLabels(code.labels).WithBlocks(code.blocks),
					new CodeInstruction(OpCodes.Ldloc, realOriginal),
					new CodeInstruction(OpCodes.Ldloc, instanceId),
					new CodeInstruction(OpCodes.Call, ((Delegate) RemapReverseArgs24).Method),
					new CodeInstruction(OpCodes.Ret)
				]);
				continue;
			}

			list.Add(code);
		}
		return list;
	}

	private static int GetLocalIndex(CodeInstruction code, bool isStore) {
		if(isStore) {
			if(code.opcode == OpCodes.Stloc_0) return 0;
			if(code.opcode == OpCodes.Stloc_1) return 1;
			if(code.opcode == OpCodes.Stloc_2) return 2;
			if(code.opcode == OpCodes.Stloc_3) return 3;
			if((code.opcode == OpCodes.Stloc || code.opcode == OpCodes.Stloc_S) && code.operand is LocalBuilder lb) return lb.LocalIndex;
		} else {
			if(code.opcode == OpCodes.Ldloc_0) return 0;
			if(code.opcode == OpCodes.Ldloc_1) return 1;
			if(code.opcode == OpCodes.Ldloc_2) return 2;
			if(code.opcode == OpCodes.Ldloc_3) return 3;
			if((code.opcode == OpCodes.Ldloc || code.opcode == OpCodes.Ldloc_S) && code.operand is LocalBuilder lb) return lb.LocalIndex;
		}
		return -1;
	}

	private static MethodBase SelectMethod24(MethodBase source, MethodBase original) => source ?? original;

	private static List<CodeInstruction> RemapReverseArgs24(List<CodeInstruction> codes, MethodBase source, MethodBase realOriginal, int instanceId) {
		if((object) source == null) return codes;
		bool sourceStatic = source.IsStatic;
		for(int i = 0; i < codes.Count; i++) {
			CodeInstruction code = codes[i];
			int idx = GetParameterIndex(code, out bool set, out bool loc);
			if(idx < 0) continue;
			int newIdx = idx == 0 && !sourceStatic ? instanceId : GetArgIndex(idx, source, realOriginal);
			if(newIdx == -1 && idx == 0 && !sourceStatic) codes[i] = new CodeInstruction(OpCodes.Ldnull).WithLabels(code.labels).WithBlocks(code.blocks);
			else codes[i] = GetParameterInstruction(newIdx, set, loc).WithLabels(code.labels).WithBlocks(code.blocks);
		}
		return codes;
	}
}
