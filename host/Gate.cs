using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Reflection.Metadata;
using System.Reflection.Metadata.Ecma335;

namespace Host
{
    // A repeatable, static assertion suite over the real assemblies. No game runtime, no GPU:
    // everything is read out of the CLI metadata in dlls/.
    //
    //   assert 1 (hard)  Verse.Graphic.DrawMeshInt's IL may only reach UnityEngine.Graphics.DrawMesh
    //   assert 2 (info)  does the UnityEngine.GUI.DrawTextureWithTexCoords chain read the GUI event
    //                    phase (Event.current.type) / check for a non-repaint phase?
    //   assert 3 (hard)  list every method that calls Waylith.Rendering.MeshDrawSubmission.Enqueue
    //
    // Exit code: 0 = all hard assertions pass, 1 = at least one failed, 2 = the harness could not run.
    static class Gate
    {
        const string DrawMesh = "UnityEngine.Graphics::DrawMesh";
        const string EnqueueOwner = "Waylith.Rendering.MeshDrawSubmission::";

        static List<Module> Mods;
        static Dictionary<long, string> EventTypeNames = new Dictionary<long, string>();

        public static int RunAll(string dir, bool forceFail)
        {
            if (!Directory.Exists(dir))
            {
                Console.WriteLine("[FATAL] dll directory not found: " + dir);
                return 2;
            }

            Mods = Meta.Load(dir);
            EventTypeNames = Meta.EnumValues(Mods, "EventType");
            Console.WriteLine("dlls: " + dir);
            Console.WriteLine("modules: " + string.Join(", ", Mods.Select(m => m.Name)));
            if (Mods.Count == 0)
            {
                Console.WriteLine("[FATAL] no managed modules with metadata found");
                return 2;
            }

            int fail = 0;
            int selfBroken = SelfTest();
            fail += selfBroken;
            fail += CheckDrawMeshInt(out int drawCalls);
            int guards = ReportGuiChain();
            fail += CheckEnqueueCallers(out int callers, out int sites, out int related);
            fail += CheckGuardTargets();
            fail += CheckGuardRegistrations();
            fail += CheckNoUnityEngineRef();
            fail += CheckWindowBridgeRelease();
            fail += CheckColdStartStructure();

            if (forceFail)
            {
                Console.WriteLine();
                Console.WriteLine("[DEMO] --force-fail: flipping assert 1 to FAIL to prove the exit code is the result");
                LastDrawOk = false;
                fail++;
            }

            Console.WriteLine();
            Console.WriteLine("[SUMMARY] assert1=" + Status(LastDrawOk)
                              + " (draw calls=" + drawCalls + ")"
                              + " assert2=INFO(phase-guards=" + guards + ")"
                              + " assert3=" + Status(LastEnqueueOk) + "(callers=" + callers + ", sites=" + sites
                              + ", related-instanced=" + related + ")"
                              + " assert4=" + Status(LastGuardOk) + "(targets)"
                              + " assert5=" + Status(LastRegOk) + "(registrations)"
                              + " assert6=" + Status(LastNoUnityOk) + "(no-UnityEngine)"
                              + " assert7=" + Status(LastWindowBridgeOk) + "(window-bridge)"
                              + " assert9=" + Status(LastColdStartOk) + "(cold-start-structure)"
                              + " selftest=" + (selfBroken == 0 ? "PASS" : "BROKEN"));
            Console.WriteLine(fail == 0 ? "RESULT: PASS" : "RESULT: FAIL (" + fail + " failing assertion(s))");
            return fail == 0 ? 0 : 1;
        }

        static string Status(bool ok) => ok ? "PASS" : "FAIL";

        static bool LastDrawOk;
        static bool LastEnqueueOk;
        static bool LastGuardOk;
        static bool LastRegOk;
        static bool LastNoUnityOk;
        static bool LastWindowBridgeOk;
        static bool LastColdStartOk;

        // ---------------------------------------------------------------- self test

        // Proves the rule actually rejects a changed call graph (mutation test), so a green
        // run cannot be green by accident.
        static int SelfTest()
        {
            int broken = 0;
            Console.WriteLine();
            Console.WriteLine("=== SELFTEST: the assert-1 rule must fail on a mutated call graph ===");
            Try("unchanged shape", true, new[] { DrawMesh }, ref broken);
            Try("mutated to Graphics.DrawMeshNow", false, new[] { "UnityEngine.Graphics::DrawMeshNow" }, ref broken);
            Try("mutated to Graphics.Internal_DrawMesh", false, new[] { "UnityEngine.Graphics::Internal_DrawMesh" }, ref broken);
            Try("bypassing the queue for MeshDrawSubmission.Enqueue", false, new[] { DrawMesh, EnqueueOwner + "Enqueue" }, ref broken);
            Try("no draw call at all", false, new string[0], ref broken);
            Console.WriteLine("  [SELFTEST] " + (broken == 0 ? "PASS (rule is mutation-sensitive)" : "BROKEN"));
            return broken;
        }

        static void Try(string label, bool expectPass, string[] calls, ref int broken)
        {
            bool pass = DrawVerdict(calls, out string why);
            bool ok = pass == expectPass;
            if (!ok) broken++;
            Console.WriteLine("  [" + (ok ? "OK" : "BROKEN") + "] " + label + ": expected "
                              + (expectPass ? "PASS" : "FAIL") + ", got " + (pass ? "PASS" : "FAIL") + " (" + why + ")");
        }

        // ---------------------------------------------------------------- assert 1

        // The rule: of all drawing/submission APIs the method touches, the only one may be
        // UnityEngine.Graphics.DrawMesh. Any other draw path (DrawMeshNow, Internal_DrawMesh,
        // DrawMeshCore, MeshDrawSubmission.Enqueue, ...) or a missing draw call is a failure.
        static bool DrawVerdict(IEnumerable<string> calls, out string why)
        {
            var draw = calls.Where(IsDrawApi).Distinct().ToList();
            if (draw.Count == 0) { why = "no draw call found"; return false; }
            var wrong = draw.Where(c => c != DrawMesh).ToList();
            if (wrong.Count > 0) { why = "unexpected draw path(s): " + string.Join(", ", wrong); return false; }
            why = "only " + DrawMesh;
            return true;
        }

        static bool IsDrawApi(string target)
        {
            int sep = target.IndexOf("::", StringComparison.Ordinal);
            string type = sep < 0 ? target : target.Substring(0, sep);
            string name = sep < 0 ? "" : target.Substring(sep + 2);
            if (type == "UnityEngine.Graphics" || type.EndsWith(".UnityEngine.Graphics", StringComparison.Ordinal)) return true;
            foreach (var k in new[] { "DrawMesh", "Enqueue", "DrawTexture", "DrawInstanced" })
                if (name.IndexOf(k, StringComparison.Ordinal) >= 0) return true;
            return false;
        }

        static int CheckDrawMeshInt(out int callCount)
        {
            callCount = 0;
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 1 (hard): Verse.Graphic.DrawMeshInt -> " + DrawMesh + " only ===");
            int bad = 0, found = 0;
            bool allOk = true;

            foreach (var m in Mods)
            {
                foreach (var h in Meta.Methods(m, "Verse.Graphic", "DrawMeshInt"))
                {
                    found++;
                    string sig = m.MethodSignature(h);
                    if (!Meta.TryBody(m, h, out byte[] il, out string err))
                    {
                        Console.WriteLine("  [FAIL] " + sig + " [" + m.Name + "]: no IL body (" + err + ")");
                        bad++;
                        continue;
                    }
                    var ins = Il.Decode(il, out string derr);
                    if (ins == null)
                    {
                        Console.WriteLine("  [FAIL] " + sig + " [" + m.Name + "]: IL undecodable (" + derr + ")");
                        bad++;
                        continue;
                    }
                    var calls = new List<string>();
                    foreach (var i in ins)
                    {
                        if (!Il.IsCall(i)) continue;
                        string t = Describe(m, i.Token);
                        if (t != null && !calls.Contains(t)) calls.Add(t);
                    }
                    callCount += calls.Count;
                    bool ok = DrawVerdict(calls, out string why);
                    Console.WriteLine("  " + (ok ? "[PASS]" : "[FAIL]") + " " + sig + "  [" + m.Name + "]  il=" + il.Length
                                      + "B  instructions=" + ins.Count);
                    Console.WriteLine("         calls (" + calls.Count + "): "
                                      + (calls.Count == 0 ? "(none)" : string.Join(", ", calls)));
                    Console.WriteLine("         verdict: " + why);
                    if (!ok) { bad++; allOk = false; }
                }
            }

            if (found == 0)
            {
                Console.WriteLine("  [FAIL] Verse.Graphic::DrawMeshInt not found in any module (the assertion would be vacuous)");
                bad++;
                allOk = false;
            }
            LastDrawOk = allOk;
            return bad;
        }

        // ---------------------------------------------------------------- assert 2

        static int ReportGuiChain()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 2 (info): does the GUI.DrawTextureWithTexCoords chain check the drawing phase? ===");
            var roots = new List<KeyValuePair<Module, MethodDefinitionHandle>>();
            foreach (var m in Mods)
                foreach (var h in Meta.Methods(m, "UnityEngine.GUI", "DrawTextureWithTexCoords"))
                    roots.Add(new KeyValuePair<Module, MethodDefinitionHandle>(m, h));

            if (roots.Count == 0)
            {
                Console.WriteLine("  [INFO] UnityEngine.GUI::DrawTextureWithTexCoords not found in the loaded dlls");
                return 0;
            }

            var seen = new HashSet<string>();
            int guardNodes = 0;
            foreach (var root in roots) Walk(root.Key, root.Value, 0, seen, ref guardNodes);

            Console.WriteLine("  [INFO] chain nodes reading the GUI event phase: " + guardNodes);
            if (guardNodes > 0)
                Console.WriteLine("  [FINDING] the chain does read Event.current.type: see the GUARD lines above. "
                                  + "Those lines name the enum value it is compared against; whether the draw call is "
                                  + "skipped on other phases is visible from the callee listed right after the guard.");
            else
                Console.WriteLine("  [FINDING] no Event.current / repaint-phase read found in the traversed chain.");
            return guardNodes;
        }

        static void Walk(Module m, MethodDefinitionHandle h, int depth, HashSet<string> seen, ref int guardNodes)
        {
            string sig = m.MethodSignature(h);
            string pad = new string(' ', depth * 3) + "[" + m.Name + " d" + depth + "] ";
            if (depth > 3) return;
            // Overloads can share one body (same RVA); walk each body once.
            var mdh = m.Md.GetMethodDefinition(h);
            string key = m.Name + "#" + (mdh.RelativeVirtualAddress != 0 ? mdh.RelativeVirtualAddress.ToString() : sig);
            if (!seen.Add(key))
            {
                Console.WriteLine(pad + sig + "  (same body as an already walked overload)");
                return;
            }

            if (!Meta.TryBody(m, h, out byte[] il, out string err))
            {
                Console.WriteLine(pad + sig + "  (no body: " + err + ")");
                return;
            }
            var ins = Il.Decode(il, out string derr);
            if (ins == null)
            {
                Console.WriteLine(pad + sig + "  (IL undecodable: " + derr + ")");
                return;
            }

            var calls = new List<string>();
            var refs = new List<string>();
            var strings = new List<string>();
            var guards = new List<string>();
            for (int i = 0; i < ins.Count; i++)
            {
                if (ins[i].Op == 0x72 && !ins[i].Prefixed)
                {
                    string s = m.UserString(ins[i].Token);
                    if (!string.IsNullOrEmpty(s)) strings.Add(s);
                    continue;
                }
                string t = Describe(m, ins[i].Token);
                if (t == null) continue;
                if (Il.IsCall(ins[i]))
                {
                    if (!calls.Contains(t)) calls.Add(t);
                    DetectGuard(m, ins, i, t, guards);
                }
                else if (!refs.Contains(t)) refs.Add(t);
            }

            Console.WriteLine(pad + sig + "  il=" + il.Length + "B");
            Console.WriteLine(pad + "  calls: " + (calls.Count == 0 ? "(none)" : string.Join(", ", calls)));
            if (refs.Count > 0) Console.WriteLine(pad + "  field/type refs: " + string.Join(", ", refs));
            foreach (var g in guards)
            {
                Console.WriteLine(pad + "  GUARD: " + g);
                guardNodes++;
            }
            foreach (var s in strings.Distinct())
                Console.WriteLine(pad + "  message: \"" + s + "\"");

            foreach (var t in calls)
            {
                int sep = t.IndexOf("::", StringComparison.Ordinal);
                if (sep < 0) continue;
                string owner = t.Substring(0, sep);
                string name = t.Substring(sep + 2);
                foreach (var m2 in Mods)
                {
                    foreach (var h2 in Meta.Methods(m2, owner, name))
                    {
                        Walk(m2, h2, depth + 1, seen, ref guardNodes);
                        break;
                    }
                }
            }
        }

        // Flags the "is the GUI in a drawing phase?" idiom: a read of Event.current.type that is
        // compared against an EventType constant, plus the call it guards.
        static void DetectGuard(Module m, List<Insn> ins, int at, string target, List<string> guards)
        {
            if (target.IndexOf("CheckOnGUI", StringComparison.Ordinal) >= 0)
            {
                guards.Add("calls " + target + " (Unity's GUI phase check helper)");
                return;
            }

            bool isType = target.EndsWith("::get_type", StringComparison.Ordinal);
            bool isCurrent = target.EndsWith("::get_current", StringComparison.Ordinal);
            if (!(isType || isCurrent) || target.IndexOf("Event", StringComparison.Ordinal) < 0) return;

            // Walk only the straight-line code that follows the read, stopping at the next call:
            // that keeps the constant we report attached to THIS read.
            long? cst = null;
            string compare = null;
            string branch = null;
            int branchAt = -1;
            int stop = Math.Min(ins.Count, at + 8);
            for (int j = at + 1; j < stop; j++)
            {
                if (Il.IsCall(ins[j])) { stop = j; break; }
                long v;
                if (Il.TryLdcI4(ins[j], out v) && cst == null) cst = v;
                if (Il.IsCompare(ins[j]) && compare == null) compare = ins[j].OpName;
                if (Il.IsBranch(ins[j]) && branch == null)
                {
                    branch = ins[j].OpName + " @IL_" + ins[j].Offset.ToString("X4");
                    branchAt = j;
                }
            }

            if (isCurrent && !isType)
            {
                guards.Add("Event.current null check" + (branch != null ? " (" + branch + ")" : ""));
                return;
            }

            string cstText = cst.HasValue ? cst.Value.ToString() : "?";
            string enumName;
            if (cst.HasValue && EventTypeNames.TryGetValue(cst.Value, out enumName))
                cstText += " (EventType." + enumName + ")";

            // What the guarded branch leads to (the call right after the branch).
            string guarded = null;
            if (branchAt >= 0)
            {
                for (int j = branchAt + 1; j < ins.Count; j++)
                {
                    if (!Il.IsCall(ins[j])) continue;
                    string t2 = Describe(m, ins[j].Token);
                    if (t2 != null) { guarded = t2; break; }
                }
            }

            guards.Add("Event.current.type compared with " + cstText
                       + (compare != null ? " (" + compare + ")" : "")
                       + (branch != null ? ", " + branch : "")
                       + (guarded != null ? " -> guarded call: " + guarded : ""));
        }

        // ---------------------------------------------------------------- assert 3

        static int CheckEnqueueCallers(out int callers, out int sites, out int related)
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 3 (hard, list must be non-empty): methods referencing " + EnqueueOwner + "Enqueue ===");
            callers = 0;
            sites = 0;
            related = 0;
            int bad = 0;

            var overloads = new List<string>();
            foreach (var m in Mods)
                foreach (var h in Meta.Methods(m, "Waylith.Rendering.MeshDrawSubmission", "Enqueue"))
                    overloads.Add(m.Name + ": " + m.MethodSignature(h));

            if (overloads.Count == 0)
            {
                Console.WriteLine("  [FAIL] Waylith.Rendering.MeshDrawSubmission::Enqueue does not exist in the loaded dlls");
                LastEnqueueOk = false;
                return 1;
            }
            Console.WriteLine("  declared overloads (" + overloads.Count + "):");
            foreach (var o in overloads) Console.WriteLine("    * " + o);

            var perCaller = new Dictionary<string, List<string>>();
            var perCallerRel = new Dictionary<string, List<string>>();
            foreach (var m in Mods)
            {
                foreach (var th in m.Md.TypeDefinitions)
                {
                    string typeName = m.TypeName(th);
                    var td = m.Md.GetTypeDefinition(th);
                    foreach (var h in td.GetMethods())
                    {
                        if (!Meta.TryBody(m, h, out byte[] il, out _)) continue;
                        var ins = Il.Decode(il, out _);
                        if (ins == null) continue;
                        foreach (var i in ins)
                        {
                            if (!Il.IsCall(i)) continue;
                            string t = Describe(m, i.Token);
                            if (t == null || !t.StartsWith(EnqueueOwner + "Enqueue", StringComparison.Ordinal)) continue;
                            string member = t.Substring(EnqueueOwner.Length);
                            bool exact = member == "Enqueue";
                            var target = exact ? perCaller : perCallerRel;
                            if (exact) sites++;
                            string key = m.Name + " | " + typeName + "::" + m.Md.GetString(m.Md.GetMethodDefinition(h).Name);
                            if (!target.ContainsKey(key)) target[key] = new List<string>();
                            target[key].Add(t);
                        }
                    }
                }
            }

            callers = perCaller.Count;
            related = perCallerRel.Count;
            Console.WriteLine("  call sites to Enqueue: " + sites + "   distinct callers: " + callers);
            foreach (var kv in perCaller.OrderBy(k => k.Key, StringComparer.Ordinal))
                Console.WriteLine("  [HIT] " + kv.Key + "   -> " + string.Join(", ", kv.Value.Distinct()));

            if (perCallerRel.Count > 0)
            {
                Console.WriteLine("  related instanced/indirect Enqueue* paths (" + related + " callers, listed for context, not part of the assertion):");
                foreach (var kv in perCallerRel.OrderBy(k => k.Key, StringComparer.Ordinal))
                    Console.WriteLine("  [REL] " + kv.Key + "   -> " + string.Join(", ", kv.Value.Distinct()));
            }

            if (callers == 0)
            {
                Console.WriteLine("  [FAIL] nothing calls " + EnqueueOwner + "Enqueue any more (the queue would be dead code)");
                bad++;
            }
            LastEnqueueOk = bad == 0;
            return bad;
        }

        static string Describe(Module m, int token)
        {
            if (token == 0) return null;
            try { return m.Describe(MetadataTokens.EntityHandle(token)); }
            catch { return null; }
        }

        // ---------------------------------------------------------------- helpers for 0.0.62 guard asserts



        static string NormType(string t)
        {
            int sp = t.IndexOf(' ');
            if (sp >= 0) t = t.Substring(0, sp);
            t = t.ToLowerInvariant();
            if (t == "int32" || t == "int") return "int";
            if (t == "single" || t == "float") return "float";
            if (t == "boolean" || t == "bool") return "bool";
            if (t == "object" || t == "class") return "obj";
            if (t.StartsWith("system.")) return t.Substring(7);
            return t;
        }

        // Compare a method signature (e.g. "Enqueue(int32, single, single)") against
        // an expected name and normalized parameter types. Returns true on a match.
        static bool SigMatches(string sig, string name, params string[] expectedTypes)
        {
            if (sig == null) return false;
            int open = sig.IndexOf('(');
            int close = sig.IndexOf(')');
            if (open < 0 || close < 0 || open >= close) return false;
            string head = sig.Substring(0, open).Trim();
            int colon = head.LastIndexOf("::");
            string methodName = colon >= 0 ? head.Substring(colon + 2).Trim() : head;
            if (methodName != name) return false;
            string body = sig.Substring(open + 1, close - open - 1).Trim();
            if (body.Length == 0) return expectedTypes.Length == 0;
            var got = body.Split(',');
            if (got.Length != expectedTypes.Length) return false;
            for (int i = 0; i < got.Length; i++)
            {
                if (NormType(got[i].Trim()) != expectedTypes[i]) return false;
            }
            return true;
        }

        static string FirstSignature(List<Module> mods, string typeFullName, string methodName)
        {
            foreach (var m in mods)
                foreach (var h in Meta.Methods(m, typeFullName, methodName))
                    return m.MethodSignature(h);
            return null;
        }

        static bool HasMethod(Module m, string typeFullName, string methodName)
        {
            foreach (var h in Meta.Methods(m, typeFullName, methodName)) return true;
            return false;
        }

        static bool HasField(Module m, string typeFullName, string fieldName)
        {
            foreach (var th in m.Md.TypeDefinitions)
            {
                if (typeFullName != null && m.TypeName(th) != typeFullName) continue;
                var td = m.Md.GetTypeDefinition(th);
                foreach (var fh in td.GetFields())
                {
                    if (m.Md.GetString(m.Md.GetFieldDefinition(fh).Name) == fieldName) return true;
                }
            }
            return false;
        }

        static bool ModuleHasType(Module m, string typeFullName)
        {
            foreach (var th in m.Md.TypeDefinitions)
                if (m.TypeName(th) == typeFullName) return true;
            return false;
        }

        static bool ModuleHasMethod(Module m, string typeFullName, string methodName)
        {
            return HasMethod(m, typeFullName, methodName);
        }

        static bool ModuleReferencesUnityEngine(Module m)
        {
            foreach (var rh in m.Md.AssemblyReferences)
            {
                var ar = m.Md.GetAssemblyReference(rh);
                string n = m.Md.GetString(ar.Name);
                if (n == "UnityEngine" || n == "UnityEngine.CoreModule") return true;
            }
            return false;
        }


        static bool HasProperty(Module m, string typeFullName, string propName)
        {
            foreach (var th in m.Md.TypeDefinitions)
            {
                if (typeFullName != null && m.TypeName(th) != typeFullName) continue;
                var td = m.Md.GetTypeDefinition(th);
                foreach (var ph in td.GetProperties())
                {
                    if (m.Md.GetString(m.Md.GetPropertyDefinition(ph).Name) == propName) return true;
                }
            }
            return false;
        }

        // ---------------------------------------------------------------- assert 4

        // The 0.0.62 guard binds to game members that must exist, and the mod must carry its
        // own down-count field and the NoFingersActive method (the mod assembly is loaded by
        // the host workflow, which builds it first).
        static int CheckGuardTargets()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 4 (hard): guard targets exist in game + mod ===");
            int bad = 0;

            // Game DLL targets.
            string[][] gameChecks =
            {
                new[] { "Ports1de.TouchGestureEngine", "Advance" },
                new[] { "Ports1de.TouchGestureEngine", "Move" },
                new[] { "PortUI.MobileTouchInput", "Process" },
                new[] { "PortUI.MobileTouchInput", "Enqueue" },
            };
            foreach (var c in gameChecks)
            {
                bool found = false;
                foreach (var m in Mods) if (HasMethod(m, c[0], c[1])) { found = true; break; }
                Console.WriteLine("  " + (found ? "[PASS]" : "[FAIL]") + " method " + c[0] + "." + c[1]);
                if (!found) bad++;
            }
            string[][] gameFields =
            {
                new[] { "Ports1de.TouchGestureEngine", "state" },
                new[] { "Ports1de.TouchGestureEngine", "lastMove" },
                new[] { "PortUI.MobileTouchInput", "drawingTool" },
                new[] { "PortUI.MobileTouchInput", "blockedTool" },
            };
            foreach (var c in gameFields)
            {
                bool found = false;
                foreach (var m in Mods) if (HasField(m, c[0], c[1])) { found = true; break; }
                Console.WriteLine("  " + (found ? "[PASS]" : "[FAIL]") + " field " + c[0] + "." + c[1]);
                if (!found) bad++;
            }

            // Verify the exact signatures the guard patches bind to (parameter types, not
            // just method names) so a signature drift fails the gate.
            var enqueueSig = FirstSignature(Mods, "PortUI.MobileTouchInput", "Enqueue");
            Console.WriteLine("  Enqueue signature: " + (enqueueSig ?? "(not found)"));
            if (enqueueSig == null || !SigMatches(enqueueSig, "Enqueue", "int", "float", "float"))
            { bad++; Console.WriteLine("  [FAIL] Enqueue signature is not Enqueue(int, float, float): " + enqueueSig); }
            var processSig = FirstSignature(Mods, "PortUI.MobileTouchInput", "Process");
            Console.WriteLine("  Process signature: " + (processSig ?? "(not found)"));
            if (processSig == null || !SigMatches(processSig, "Process", "bool"))
            { bad++; Console.WriteLine("  [FAIL] Process signature is not Process(bool): " + processSig); }

            // Mod: down-count field + NoFingersActive method.
            Module mod = null;
            foreach (var m in Mods) if (m.Name == "WTIOUnifiedTouchFix") { mod = m; break; }
            if (mod == null)
            {
                Console.WriteLine("  [FAIL] WTIOUnifiedTouchFix assembly not loaded (host must build the mod)");
                bad++;
            }
            else
            {
                bool hasDown = HasField(mod, "AgentTouchFix.ColdStartGestureGuard", "_downCount");
                Console.WriteLine("  " + (hasDown ? "[PASS]" : "[FAIL]") + " field AgentTouchFix.ColdStartGestureGuard._downCount");
                if (!hasDown) bad++;
                bool hasNoFingers = HasMethod(mod, "AgentTouchFix.ColdStartGestureGuard", "NoFingersActive");
                Console.WriteLine("  " + (hasNoFingers ? "[PASS]" : "[FAIL]") + " method AgentTouchFix.ColdStartGestureGuard.NoFingersActive");
                if (!hasNoFingers) bad++;

                // Invoke the mod's own resolvers with the game assemblies loaded, so a
                // wrong namespaced name turns red here instead of silently failing at runtime.
                foreach (var r in new[] { "ResolveEngine", "ResolveMobileInput" })
                {
                    bool ok = false;
                    string why = "not invoked";
                    try
                    {
                        string dir = System.IO.Path.GetDirectoryName(mod.File);
                        foreach (var dep in new[] { "PortUI.dll", "Assembly-CSharp.dll", "RimWorld.dll", "UnityStubs.dll", "0Harmony.dll" })
                        {
                            string p = Path.Combine(dir, dep);
                            if (File.Exists(p)) { try { Assembly.LoadFrom(p); } catch { } }
                        }
                        string modPath = Path.Combine(dir, "WTIOUnifiedTouchFix.dll");
                        var modAsm = File.Exists(modPath) ? Assembly.LoadFrom(modPath) : null;
                        var resolver = modAsm?.GetType("AgentTouchFix.ColdStartGestureGuard")?.GetMethod(r, BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        if (resolver != null)
                        {
                            object result = resolver.Invoke(null, null);
                            ok = result != null;
                            why = ok ? "resolved" : "returned null";
                        }
                        else why = "resolver method not found";
                    }
                    catch (Exception e) { why = "invoke threw: " + e.GetType().Name; }
                    Console.WriteLine("  " + (ok ? "[PASS]" : "[FAIL]") + " resolver ColdStartGestureGuard." + r + " (" + why + ")");
                    if (!ok) bad++;
                }
            }

            LastGuardOk = bad == 0;
            return bad;
        }

        // ---------------------------------------------------------------- assert 5

        // The guard must actually be compiled into the mod assembly with its patch methods.
        // 1.33.0 drops the per-frame watchdog (Advance_Postfix) and its registration, so only
        // the Process/Move hooks are asserted here.
        static int CheckGuardRegistrations()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 5 (hard): ColdStartGestureGuard present with its patch methods (watchdog dropped) ===");
            int bad = 0;
            Module mod = null;
            foreach (var m in Mods) if (m.Name == "WTIOUnifiedTouchFix") { mod = m; break; }
            if (mod == null)
            {
                Console.WriteLine("  [FAIL] WTIOUnifiedTouchFix assembly not found");
                bad++;
                LastRegOk = false;
                return bad;
            }
            bool hasType = ModuleHasType(mod, "AgentTouchFix.ColdStartGestureGuard");
            Console.WriteLine("  " + (hasType ? "[PASS]" : "[FAIL]") + " type AgentTouchFix.ColdStartGestureGuard");
            if (!hasType) bad++;
            string[][] methods =
            {
                new[] { "AgentTouchFix.ColdStartGestureGuard", "Process_Postfix" },
                new[] { "AgentTouchFix.ColdStartGestureGuard", "Move_Prefix" },
            };
            foreach (var mm in methods)
            {
                bool found = HasMethod(mod, mm[0], mm[1]);
                Console.WriteLine("  " + (found ? "[PASS]" : "[FAIL]") + " method " + mm[0] + "." + mm[1]);
                if (!found) bad++;
            }
            LastRegOk = bad == 0;
            return bad;
        }

        // ---------------------------------------------------------------- assert 6

        // The mod must not reference UnityEngine at compile time (CI guard).
        static int CheckNoUnityEngineRef()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 6 (hard): mod assembly does not reference UnityEngine ===");
            int bad = 0;
            foreach (var m in Mods)
            {
                if (m.Name != "WTIOUnifiedTouchFix") continue;
                bool refs = ModuleReferencesUnityEngine(m);
                Console.WriteLine("  " + (refs ? "[FAIL]" : "[PASS]") + " WTIOUnifiedTouchFix references UnityEngine: " + refs);
                if (refs) bad++;
            }
            LastNoUnityOk = bad == 0;
            return bad;
        }

        // ---------------------------------------------------------------- assert 7

        // 1.31.3: the windowrelease bridge must resolve by signature via the mod's own
        // ResolveCandidates (scanning every loaded assembly for OnButton + IsGamePointer) to a
        // type whose full name
        // ends in WindowInputBridge (the real type on 0.0.62 is RimWorldWaylith.WindowInputBridge,
        // not RimWorld.WindowInputBridge), with OnButton(window, ref PointerEvent, bool) and
        // IsGamePointer(ref PointerEvent) -> bool. We invoke the mod's own resolver with the real
        // assemblies loaded; if that cannot load we fall back to a metadata-only scan of
        // RimWorld.dll + Waylith.dll.
        static int CheckWindowBridgeRelease()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 7 (hard): WindowInputBridge resolution (RimWorld.dll + Waylith.dll) ===");
            int bad = 0;

            string resolvedName = null;
            bool shapeOk = false;
            string why = "not resolved";

            try
            {
                Module mod = null;
                foreach (var m in Mods) if (m.Name == "WTIOUnifiedTouchFix") { mod = m; break; }
                if (mod != null)
                {
                    string dir = System.IO.Path.GetDirectoryName(mod.File);
                    foreach (var dep in new[] { "RimWorld.dll", "Waylith.dll", "PortUI.dll", "Assembly-CSharp.dll", "UnityStubs.dll", "0Harmony.dll" })
                    {
                        string p = Path.Combine(dir, dep);
                        if (File.Exists(p))
                        {
                            // Load by bytes: Assembly.LoadFrom can fail on assemblies whose UnityEngine
                            // references are absent; byte[] loading still registers the assembly in the
                            // AppDomain so the mod's ResolveCandidates (AppDomain.GetAssemblies) can see it.
                            try { Assembly.Load(File.ReadAllBytes(p)); }
                            catch { try { Assembly.LoadFrom(p); } catch { } }
                        }
                    }
                    string modPath = Path.Combine(dir, "WTIOUnifiedTouchFix.dll");
                    if (File.Exists(modPath))
                    {
                        var modAsm = Assembly.LoadFrom(modPath);
                        var t = modAsm.GetType("AgentTouchFix.WindowBridgeReleasePatch");
                        var resolver = t?.GetMethod("ResolveCandidates", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
                        if (resolver != null)
                        {
                            object result = resolver.Invoke(null, new object[] { 0 });
                            List<Type> found = result as List<Type>;
                            if (found != null && found.Count > 0)
                            {
                                resolvedName = found[0].FullName;
                                shapeOk = WindowBridgeShapeOk(found[0]);
                                why = shapeOk ? "resolved+shape-ok" : "resolved but shape mismatch";
                            }
                            else why = "resolver returned empty";
                        }
                        else why = "ResolveCandidates not found";
                    }
                    else why = "mod dll not on disk";
                }
                else why = "mod assembly not loaded";
            }
            catch (Exception e) { why = "invoke threw: " + e.GetType().Name; }

            if (resolvedName != null)
            {
                bool nameOk = resolvedName.EndsWith("WindowInputBridge", StringComparison.Ordinal);
                Console.WriteLine("  resolver -> " + resolvedName + " (name-ok=" + nameOk + ", " + why + ")");
                if (!nameOk) { bad++; Console.WriteLine("  [FAIL] resolved type full name does not end in WindowInputBridge: " + resolvedName); }
                if (!shapeOk) { bad++; Console.WriteLine("  [FAIL] OnButton/IsGamePointer shape wrong on " + resolvedName); }
                LastWindowBridgeOk = (bad == 0);
                return bad;
            }

            Console.WriteLine("  resolver unavailable (" + why + "); falling back to metadata scan");
            bool metaFound = false;
            foreach (var m in Mods)
            {
                if (m.Name != "RimWorld" && m.Name != "Waylith") continue;
                foreach (var th in m.Md.TypeDefinitions)
                {
                    string full = m.TypeName(th);
                    if (!full.EndsWith("WindowInputBridge", StringComparison.Ordinal)) continue;
                    bool onButtonOk = false; string onButtonSig = null;
                    foreach (var h in Meta.Methods(m, full, "OnButton"))
                    {
                        onButtonSig = m.MethodSignature(h);
                        onButtonOk = OnButtonShapeOkSig(onButtonSig);
                        if (onButtonOk) break;
                    }
                    bool igpOk = false;
                    foreach (var h in Meta.Methods(m, full, "IsGamePointer"))
                    {
                        if (IsGamePointerShapeOkSig(m.MethodSignature(h))) { igpOk = true; break; }
                    }
                    Console.WriteLine("  candidate " + full + " onButton=" + onButtonSig + " isGamePointer=" + igpOk);
                    if (onButtonOk && igpOk) { metaFound = true; resolvedName = full; break; }
                }
                if (metaFound) break;
            }
            if (!metaFound) { bad++; Console.WriteLine("  [FAIL] no WindowInputBridge type with OnButton+IsGamePointer shape found in RimWorld.dll/Waylith.dll"); }
            LastWindowBridgeOk = (bad == 0);
            return bad;
        }

        static bool WindowBridgeShapeOk(Type t)
        {
            var onButton = t.GetMethod("OnButton", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (onButton == null) return false;
            var p = onButton.GetParameters();
            if (p.Length != 3) return false;
            if (p[2].ParameterType != typeof(bool)) return false;
            if (!p[1].ParameterType.IsByRef) return false;
            var igp = t.GetMethod("IsGamePointer", BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly);
            if (igp == null) return false;
            var ip = igp.GetParameters();
            if (ip.Length != 1) return false;
            if (!ip[0].ParameterType.IsByRef) return false;
            if (igp.ReturnType != typeof(bool)) return false;
            return true;
        }

        static bool OnButtonShapeOkSig(string sig)
        {
            if (sig == null) return false;
            int open = sig.IndexOf('('); int close = sig.LastIndexOf(')');
            if (open < 0 || close < 0 || open >= close) return false;
            string body = sig.Substring(open + 1, close - open - 1);
            string[] ps = body.Split(new[] { ", " }, StringSplitOptions.None);
            if (ps.Length != 3) return false;
            if (!ps[1].StartsWith("ref ", StringComparison.Ordinal)) return false;
            return ps[2].StartsWith("bool", StringComparison.Ordinal);
        }


        static bool IsGamePointerShapeOkSig(string sig)
        {
            if (sig == null) return false;
            int open = sig.IndexOf('('); int close = sig.LastIndexOf(')');
            if (open < 0 || close < 0 || open >= close) return false;
            string body = sig.Substring(open + 1, close - open - 1);
            string[] ps = body.Split(new[] { ", " }, StringSplitOptions.None);
            if (ps.Length != 1) return false;
            return ps[0].StartsWith("ref ", StringComparison.Ordinal);
        }

        // ---------------------------------------------------------------- assert 9

        // 1.33.0: symmetric button release (raise->lower) + cold-start reset; the per-frame
        // watchdog is dropped. Structural only: reads the mod assembly metadata, no game runtime.
        // ColdStartGestureGuard must no longer carry the time constants or the watchdog hooks, and
        // WindowBridgeReleasePatch must carry the Raised[] bookkeeping plus the QueueMouseButton
        // release path.
        static int CheckColdStartStructure()
        {
            Console.WriteLine();
            Console.WriteLine("=== ASSERT 9 (hard): ColdStartGestureGuard structure (engine/mouse reset, no time constants) + WindowBridgeReleasePatch release path ===");
            int bad = 0;
            Module mod = null;
            foreach (var m in Mods) if (m.Name == "WTIOUnifiedTouchFix") { mod = m; break; }
            if (mod == null)
            {
                Console.WriteLine("  [FAIL] WTIOUnifiedTouchFix assembly not loaded (host must build the mod)");
                LastColdStartOk = false;
                return bad + 1;
            }

            bool hasType = ModuleHasType(mod, "AgentTouchFix.ColdStartGestureGuard");
            Console.WriteLine("  " + (hasType ? "[PASS]" : "[FAIL]") + " type AgentTouchFix.ColdStartGestureGuard");
            if (!hasType) { bad++; LastColdStartOk = false; return bad; }

            bool hasRelease = HasMethodAccess(mod, "AgentTouchFix.ColdStartGestureGuard", "ReleaseMouseButtons",
                MethodAttributes.Private | MethodAttributes.Static);
            Console.WriteLine("  " + (hasRelease ? "[PASS]" : "[FAIL]") + " private static method ReleaseMouseButtons");
            if (!hasRelease) bad++;

            bool hasResetTest = HasMethodAccess(mod, "AgentTouchFix.ColdStartGestureGuard", "ResetForTest",
                MethodAttributes.Assembly | MethodAttributes.Static);
            bool hasColdStart = HasMethodAccess(mod, "AgentTouchFix.ColdStartGestureGuard", "ColdStartReset",
                MethodAttributes.Private | MethodAttributes.Static);
            if (hasResetTest)
            {
                Console.WriteLine("  [PASS] internal static method ResetForTest");
            }
            else if (hasColdStart)
            {
                Console.WriteLine("  [PASS] ColdStartReset present (ResetForTest absent, cold-start reset exists)");
            }
            else
            {
                Console.WriteLine("  [FAIL] neither internal static ResetForTest nor ColdStartReset found");
                bad++;
            }

            string[] goneFields = { "StuckMs", "TwoFingerStuckMs", "TwoFingerStuckFrames" };
            foreach (var f in goneFields)
            {
                bool present = HasField(mod, "AgentTouchFix.ColdStartGestureGuard", f);
                Console.WriteLine("  " + (present ? "[FAIL]" : "[PASS]") + " field " + f + " absent");
                if (present) bad++;
            }

            string[] goneMethods = { "Advance_Postfix", "ResetStuckTwoFinger" };
            foreach (var mname in goneMethods)
            {
                bool present = HasMethod(mod, "AgentTouchFix.ColdStartGestureGuard", mname);
                Console.WriteLine("  " + (present ? "[FAIL]" : "[PASS]") + " method " + mname + " absent");
                if (present) bad++;
            }

            bool hasRaised = HasStaticFieldContaining(mod, "AgentTouchFix.WindowBridgeReleasePatch", "Raised");
            Console.WriteLine("  " + (hasRaised ? "[PASS]" : "[FAIL]") + " static field AgentTouchFix.WindowBridgeReleasePatch.*Raised*");
            if (!hasRaised) bad++;

            bool hasQueue = TypeMentions(mod, "AgentTouchFix.WindowBridgeReleasePatch", "QueueMouseButton");
            Console.WriteLine("  " + (hasQueue ? "[PASS]" : "[FAIL]") + " WindowBridgeReleasePatch mentions QueueMouseButton");
            if (!hasQueue) bad++;

            LastColdStartOk = bad == 0;
            return bad;
        }

        static bool HasStaticFieldContaining(Module m, string typeFullName, string part)
        {
            foreach (var th in m.Md.TypeDefinitions)
            {
                if (typeFullName != null && m.TypeName(th) != typeFullName) continue;
                var td = m.Md.GetTypeDefinition(th);
                foreach (var fh in td.GetFields())
                {
                    string nm = m.Md.GetString(m.Md.GetFieldDefinition(fh).Name);
                    if (nm.Contains(part)) return true;
                }
            }
            return false;
        }

        // True if any method of the type references the given name: either a compile-time
        // MemberReference named `token` whose parent is the type, or a user string `token`
        // loaded in the type's bodies (covers reflection-only invocation).
        static bool TypeMentions(Module m, string typeFullName, string token)
        {
            foreach (var h in Meta.Methods(m, typeFullName, null))
            {
                if (!Meta.TryBody(m, h, out var il, out _)) continue;
                for (int i = 0; i + 4 < il.Length; i++)
                {
                    if (il[i] == 0x72) // ldstr
                    {
                        int t = il[i + 1] | (il[i + 2] << 8) | (il[i + 3] << 16) | (il[i + 4] << 24);
                        string s = m.UserString(t);
                        if (s != null && s.Contains(token)) return true;
                        i += 4;
                    }
                }
            }
            foreach (var mrh in m.Md.MemberReferences)
            {
                var mr = m.Md.GetMemberReference(mrh);
                if (m.Md.GetString(mr.Name) != token) continue;
                if (m.ParentName(mr.Parent) == typeFullName) return true;
            }
            return false;
        }

        static bool HasMethodAccess(Module m, string typeFullName, string methodName, MethodAttributes expect)
        {
            foreach (var th in m.Md.TypeDefinitions)
            {
                if (typeFullName != null && m.TypeName(th) != typeFullName) continue;
                var td = m.Md.GetTypeDefinition(th);
                foreach (var h in td.GetMethods())
                {
                    var md = m.Md.GetMethodDefinition(h);
                    if (m.Md.GetString(md.Name) != methodName) continue;
                    return (md.Attributes & expect) == expect;
                }
            }
            return false;
        }
    }
}
