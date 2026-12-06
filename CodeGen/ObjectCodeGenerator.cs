using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using BananaCompiler.Parser;

namespace BananaCompiler.CodeGen;

/// <summary>Resultado estructurado de la generación de código ensamblador NASM x86-64 (win64).</summary>
public sealed record ObjectCodeResult(
    string AssemblyCode,
    IReadOnlyList<string> Variables,
    IReadOnlyList<string> Temporales,
    IReadOnlyList<string> StringLiterals,
    int InstructionCount);

/// <summary>
/// Traduce una secuencia de cuádruplos (originales u optimizados) a código
/// ensamblador NASM de 64 bits para Windows 11 (formato win64 / Microsoft x64 ABI).
/// </summary>
public static partial class ObjectCodeGenerator
{
    [GeneratedRegex(@"^T\d+$", RegexOptions.Compiled)]
    private static partial Regex TemporalRegex();

    [GeneratedRegex(@"[^A-Za-z0-9_]", RegexOptions.Compiled)]
    private static partial Regex NonIdentifierRegex();

    public static ObjectCodeResult Generar(
        IReadOnlyList<Cuadruplo> cuadruplos,
        IReadOnlyList<SymbolAssignment>? simbolos = null,
        string? programName = null)
    {
        ArgumentNullException.ThrowIfNull(cuadruplos);
        return new Generador(cuadruplos, simbolos ?? [], programName).Ejecutar();
    }

    private sealed class Generador
    {
        private readonly IReadOnlyList<Cuadruplo> cuadruplos;
        private readonly string programName;
        private readonly Dictionary<string, string?> symbolTypes = new(StringComparer.Ordinal);
        private readonly List<string> variables = [];
        private readonly HashSet<string> variableSet = new(StringComparer.Ordinal);
        private readonly List<string> temporales = [];
        private readonly HashSet<string> temporalSet = new(StringComparer.Ordinal);
        private readonly List<string> stringLiterals = [];
        private readonly Dictionary<string, string> stringLabels = new(StringComparer.Ordinal);
        private readonly List<(string Label, string Literal)> floatConstants = [];
        private readonly Dictionary<string, string> floatLabels = new(StringComparer.Ordinal);

        private readonly List<string> textLines = [];
        private readonly List<List<string>> compiledFunctions = [];
        private readonly Dictionary<string, Dictionary<string, int>> functionLocalOffsets = new(StringComparer.Ordinal);
        private readonly List<string> pendingCallArgs = [];
        private List<string> activeLines;
        private Dictionary<string, int>? activeLocalOffsets;
        private int currentParamIndex;
        private bool usesPrintf;
        private bool usesScanf;
        private bool usesRand;
        private bool usesSystem;
        private bool usesMove;
        private bool usesPow;
        private bool usesFloatFmt;
        private int instructionCount;

        public Generador(
            IReadOnlyList<Cuadruplo> cuadruplos,
            IReadOnlyList<SymbolAssignment> simbolos,
            string? programName)
        {
            this.cuadruplos = cuadruplos;
            this.programName = string.IsNullOrWhiteSpace(programName) ? "BananaProgram" : programName;
            activeLines = textLines;

            foreach (SymbolAssignment s in simbolos)
            {
                if (!string.IsNullOrWhiteSpace(s.Name) && !symbolTypes.ContainsKey(s.Name))
                    symbolTypes[s.Name] = s.DataType;
            }
        }

        public ObjectCodeResult Ejecutar()
        {
            RecolectarSimbolosYConstantes();
            GenerarCuerpo();

            string asm = EnsamblarDocumento();
            return new ObjectCodeResult(
                AssemblyCode: asm,
                Variables: variables,
                Temporales: temporales,
                StringLiterals: stringLiterals,
                InstructionCount: instructionCount);
        }

        private void RecolectarSimbolosYConstantes()
        {
            Dictionary<string, int>? currentFuncLocals = null;

            foreach (Cuadruplo q in cuadruplos)
            {
                switch (q.Op)
                {
                    case "func_begin":
                        currentFuncLocals = new Dictionary<string, int>(StringComparer.Ordinal);
                        functionLocalOffsets[q.Resultado] = currentFuncLocals;
                        continue;

                    case "func_end":
                        currentFuncLocals = null;
                        continue;

                    case "param_def":
                        RegistrarOperando(q.Resultado, currentFuncLocals);
                        continue;

                    case "call":
                        RegistrarOperando(q.Resultado, currentFuncLocals);
                        continue;

                    case "label":
                    case "goto":
                    case "error":
                        continue;

                    case "ifFalse":
                    case "ifTrue":
                    case "param":
                    case "ret":
                        RegistrarOperando(q.Arg1, currentFuncLocals);
                        continue;

                    default:
                        RegistrarOperando(q.Arg1, currentFuncLocals);
                        RegistrarOperando(q.Arg2, currentFuncLocals);
                        RegistrarOperando(q.Resultado, currentFuncLocals);
                        break;
                }
            }
        }

        private void RegistrarOperando(string operando, Dictionary<string, int>? funcLocals)
        {
            if (string.IsNullOrWhiteSpace(operando) || operando is "_" or "?")
                return;

            if (EsCadenaLiteral(operando))
            {
                ObtenerEtiquetaCadena(operando);
                return;
            }

            if (EsLiteralBooleano(operando) || EsLiteralEntero(operando))
                return;

            if (EsLiteralFlotante(operando))
            {
                ObtenerEtiquetaFlotante(operando);
                return;
            }

            if (funcLocals is not null)
            {
                if (!funcLocals.ContainsKey(operando))
                    funcLocals[operando] = (funcLocals.Count + 1) * 8;
                return;
            }

            if (TemporalRegex().IsMatch(operando))
            {
                if (temporalSet.Add(operando))
                    temporales.Add(operando);
                return;
            }

            if (variableSet.Add(operando))
                variables.Add(operando);
        }

        private void GenerarCuerpo()
        {
            foreach (Cuadruplo q in cuadruplos)
            {
                activeLines.Add($"    ; [{q.Op}, {q.Arg1}, {q.Arg2}, {q.Resultado}]");

                switch (q.Op)
                {
                    case "label":
                        activeLines.Add($"{SanitizarEtiqueta(q.Resultado)}:");
                        break;

                    case "goto":
                        Emit($"jmp {SanitizarEtiqueta(q.Resultado)}");
                        break;

                    case "ifFalse":
                        CargarEnRegistro("rax", q.Arg1);
                        Emit("cmp rax, 0");
                        Emit($"je {SanitizarEtiqueta(q.Resultado)}");
                        break;

                    case "ifTrue":
                        CargarEnRegistro("rax", q.Arg1);
                        Emit("cmp rax, 0");
                        Emit($"jne {SanitizarEtiqueta(q.Resultado)}");
                        break;

                    case "=":
                        CargarEnRegistro("rax", q.Arg1);
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        if (EsCadenaLiteral(q.Arg1) && !symbolTypes.ContainsKey(q.Resultado))
                            symbolTypes[q.Resultado] = SemanticTypes.String;
                        break;

                    case "+":
                        if (string.IsNullOrEmpty(q.Arg2) || q.Arg2 == "_")
                        {
                            CargarEnRegistro("rax", q.Arg1);
                            GuardarDesdeRegistro(q.Resultado, "rax");
                        }
                        else
                        {
                            CargarEnRegistro("rax", q.Arg1);
                            CargarEnRegistro("rbx", q.Arg2);
                            Emit("add rax, rbx");
                            GuardarDesdeRegistro(q.Resultado, "rax");
                        }
                        break;

                    case "-":
                        if (string.IsNullOrEmpty(q.Arg2) || q.Arg2 == "_")
                        {
                            CargarEnRegistro("rax", q.Arg1);
                            Emit("neg rax");
                            GuardarDesdeRegistro(q.Resultado, "rax");
                        }
                        else
                        {
                            CargarEnRegistro("rax", q.Arg1);
                            CargarEnRegistro("rbx", q.Arg2);
                            Emit("sub rax, rbx");
                            GuardarDesdeRegistro(q.Resultado, "rax");
                        }
                        break;

                    case "*":
                        CargarEnRegistro("rax", q.Arg1);
                        CargarEnRegistro("rbx", q.Arg2);
                        Emit("imul rax, rbx");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "/":
                        CargarEnRegistro("rax", q.Arg1);
                        CargarEnRegistro("rbx", q.Arg2);
                        Emit("cqo");
                        Emit("idiv rbx");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "%":
                        CargarEnRegistro("rax", q.Arg1);
                        CargarEnRegistro("rbx", q.Arg2);
                        Emit("cqo");
                        Emit("idiv rbx");
                        GuardarDesdeRegistro(q.Resultado, "rdx");
                        break;

                    case "^":
                        usesPow = true;
                        CargarEnRegistro("rcx", q.Arg1);
                        CargarEnRegistro("rdx", q.Arg2);
                        Emit("call __banana_pow");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "<":
                    case "<=":
                    case ">":
                    case ">=":
                    case "==":
                    case "!=":
                        EmitirRelacional(q.Op, q.Arg1, q.Arg2, q.Resultado);
                        break;

                    case "&&":
                    case "and":
                        CargarEnRegistro("rax", q.Arg1);
                        Emit("cmp rax, 0");
                        Emit("setne al");
                        Emit("movzx rax, al");
                        CargarEnRegistro("rbx", q.Arg2);
                        Emit("cmp rbx, 0");
                        Emit("setne bl");
                        Emit("movzx rbx, bl");
                        Emit("and rax, rbx");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "||":
                    case "or":
                        CargarEnRegistro("rax", q.Arg1);
                        CargarEnRegistro("rbx", q.Arg2);
                        Emit("or rax, rbx");
                        Emit("cmp rax, 0");
                        Emit("setne al");
                        Emit("movzx rax, al");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "!":
                    case "not":
                        CargarEnRegistro("rax", q.Arg1);
                        Emit("cmp rax, 0");
                        Emit("sete al");
                        Emit("movzx rax, al");
                        GuardarDesdeRegistro(q.Resultado, "rax");
                        break;

                    case "write":
                        EmitirWrite(q.Arg1);
                        break;

                    case "read":
                        EmitirRead(q.Resultado);
                        break;

                    case "rand":
                        EmitirRand(q.Arg1, q.Resultado);
                        break;

                    case "move":
                        EmitirMove(q.Arg1, q.Arg2);
                        break;

                    case "clear":
                        usesSystem = true;
                        Emit("lea rcx, [cmd_cls]");
                        Emit("call system");
                        break;

                    case "func_begin":
                        IniciarFuncion(q.Resultado);
                        break;

                    case "param_def":
                        RecibirParametro(q.Resultado);
                        break;

                    case "ret":
                        EmitirRetorno(q.Arg1);
                        break;

                    case "func_end":
                        FinalizarFuncion();
                        break;

                    case "param":
                        pendingCallArgs.Add(q.Arg1);
                        break;

                    case "call":
                        EmitirLlamada(q.Arg1, q.Resultado);
                        break;

                    case "error":
                        activeLines.Add($"    ; ERROR omitido en generación: {q.Arg1}");
                        break;

                    default:
                        activeLines.Add($"    ; Operación no mapeada: {q.Op}");
                        break;
                }
            }
        }

        private void EmitirRelacional(string op, string arg1, string arg2, string resultado)
        {
            string setInstr = op switch
            {
                "<" => "setl al",
                "<=" => "setle al",
                ">" => "setg al",
                ">=" => "setge al",
                "==" => "sete al",
                "!=" => "setne al",
                _ => "sete al"
            };

            CargarEnRegistro("rax", arg1);
            CargarEnRegistro("rbx", arg2);
            Emit("cmp rax, rbx");
            Emit(setInstr);
            Emit("movzx rax, al");
            GuardarDesdeRegistro(resultado, "rax");
        }

        private void EmitirWrite(string arg1)
        {
            usesPrintf = true;

            if (EsCadenaLiteral(arg1))
            {
                string label = ObtenerEtiquetaCadena(arg1);
                Emit("lea rcx, [fmt_str]");
                Emit($"lea rdx, [{label}]");
                Emit("call printf");
                return;
            }

            string? tipo = ObtenerTipo(arg1);
            if (tipo == SemanticTypes.String)
            {
                Emit("lea rcx, [fmt_str]");
                CargarEnRegistro("rdx", arg1);
                Emit("call printf");
                return;
            }

            if (tipo is SemanticTypes.Decimal or SemanticTypes.Exponential || EsLiteralFlotante(arg1))
            {
                usesFloatFmt = true;
                Emit("lea rcx, [fmt_float]");
                CargarEnRegistro("rdx", arg1);
                Emit("movq xmm1, rdx");
                Emit("call printf");
                return;
            }

            Emit("lea rcx, [fmt_int]");
            CargarEnRegistro("rdx", arg1);
            Emit("call printf");
        }

        private void EmitirRead(string destino)
        {
            usesScanf = true;
            Emit("lea rcx, [fmt_read]");
            Emit($"lea rdx, [{NombreMemoria(destino)}]");
            Emit("call scanf");
        }

        private void EmitirRand(string limite, string destino)
        {
            usesRand = true;
            int tag = instructionCount;
            Emit("call rand");
            Emit("cdqe");
            CargarEnRegistro("rbx", limite);
            Emit("cmp rbx, 0");
            Emit($"jle .skip_rand_mod_{tag}");
            Emit("cqo");
            Emit("idiv rbx");
            Emit("mov rax, rdx");
            activeLines.Add($".skip_rand_mod_{tag}:");
            GuardarDesdeRegistro(destino, "rax");
        }

        private void EmitirMove(string x, string y)
        {
            usesPrintf = true;
            usesMove = true;
            Emit("lea rcx, [fmt_move]");
            CargarEnRegistro("rdx", y);
            CargarEnRegistro("r8", x);
            Emit("call printf");
        }

        private void CargarEnRegistro(string registro, string operando)
        {
            if (string.IsNullOrWhiteSpace(operando) || operando is "_" or "?")
            {
                Emit($"xor {registro}, {registro}");
                return;
            }

            if (EsCadenaLiteral(operando))
            {
                string label = ObtenerEtiquetaCadena(operando);
                Emit($"lea {registro}, [{label}]");
                return;
            }

            if (EsLiteralBooleano(operando, out long boolVal))
            {
                Emit(boolVal == 0 ? $"xor {registro}, {registro}" : $"mov {registro}, {boolVal}");
                return;
            }

            if (EsLiteralEntero(operando, out long intVal))
            {
                Emit(intVal == 0 ? $"xor {registro}, {registro}" : $"mov {registro}, {intVal}");
                return;
            }

            if (EsLiteralFlotante(operando))
            {
                string label = ObtenerEtiquetaFlotante(operando);
                Emit($"mov {registro}, [{label}]");
                return;
            }

            Emit($"mov {registro}, [{NombreMemoria(operando)}]");
        }

        private void GuardarDesdeRegistro(string destino, string registro)
        {
            if (string.IsNullOrWhiteSpace(destino) || destino is "_" or "?")
                return;

            Emit($"mov [{NombreMemoria(destino)}], {registro}");
        }

        private void IniciarFuncion(string nombre)
        {
            activeLocalOffsets = functionLocalOffsets.TryGetValue(nombre, out Dictionary<string, int>? locals)
                ? locals
                : [];
            currentParamIndex = 0;

            int localBytes = activeLocalOffsets.Count * 8;
            int frameSize = ((localBytes + 32 + 15) / 16) * 16;

            var fnLines = new List<string>
            {
                $"fn_{SanitizarEtiqueta(nombre)}:",
                "    push rbp",
                "    mov rbp, rsp",
                $"    sub rsp, {frameSize}          ; Variables locales ({localBytes} B) + shadow space (32 B)"
            };

            activeLines = fnLines;
            compiledFunctions.Add(fnLines);
        }

        private void RecibirParametro(string nombre)
        {
            string[] regArgs = ["rcx", "rdx", "r8", "r9"];
            if (currentParamIndex < regArgs.Length)
            {
                GuardarDesdeRegistro(nombre, regArgs[currentParamIndex]);
            }
            else
            {
                int stackOffset = 48 + (currentParamIndex - 4) * 8;
                Emit($"mov rax, [rbp + {stackOffset}]");
                GuardarDesdeRegistro(nombre, "rax");
            }
            currentParamIndex++;
        }

        private void EmitirRetorno(string valor)
        {
            if (string.IsNullOrWhiteSpace(valor) || valor == "_")
                Emit("xor rax, rax");
            else
                CargarEnRegistro("rax", valor);

            Emit("mov rsp, rbp");
            Emit("pop rbp");
            Emit("ret");
        }

        private void FinalizarFuncion()
        {
            Emit("xor rax, rax");
            Emit("mov rsp, rbp");
            Emit("pop rbp");
            Emit("ret");

            activeLines = textLines;
            activeLocalOffsets = null;
            currentParamIndex = 0;
        }

        private void EmitirLlamada(string nombre, string destino)
        {
            string[] regArgs = ["rcx", "rdx", "r8", "r9"];
            int totalArgs = pendingCallArgs.Count;
            int stackArgs = Math.Max(0, totalArgs - regArgs.Length);
            bool padAlignment = stackArgs % 2 == 1;

            if (padAlignment)
                Emit("sub rsp, 8");

            for (int i = totalArgs - 1; i >= regArgs.Length; i--)
            {
                CargarEnRegistro("rax", pendingCallArgs[i]);
                Emit("push rax");
            }

            int regCount = Math.Min(totalArgs, regArgs.Length);
            for (int i = 0; i < regCount; i++)
                CargarEnRegistro(regArgs[i], pendingCallArgs[i]);

            pendingCallArgs.Clear();

            if (stackArgs > 0)
                Emit("sub rsp, 32");

            Emit($"call fn_{SanitizarEtiqueta(nombre)}");

            int cleanupBytes = (stackArgs > 0 ? 32 : 0) + stackArgs * 8 + (padAlignment ? 8 : 0);
            if (cleanupBytes > 0)
                Emit($"add rsp, {cleanupBytes}");

            if (!string.IsNullOrWhiteSpace(destino) && destino != "_")
                GuardarDesdeRegistro(destino, "rax");
        }

        private void Emit(string instruccion)
        {
            activeLines.Add($"    {instruccion}");
            instructionCount++;
        }

        private string? ObtenerTipo(string operando) =>
            symbolTypes.TryGetValue(operando, out string? tipo) ? tipo : null;

        private string NombreMemoria(string operando)
        {
            if (activeLocalOffsets is not null && activeLocalOffsets.TryGetValue(operando, out int offset))
                return $"rbp - {offset}";

            string limpio = NonIdentifierRegex().Replace(operando, "_");
            return TemporalRegex().IsMatch(operando) ? $"t_{limpio}" : $"v_{limpio}";
        }

        private static string SanitizarEtiqueta(string etiqueta) =>
            NonIdentifierRegex().Replace(etiqueta, "_");

        private string ObtenerEtiquetaCadena(string literal)
        {
            if (stringLabels.TryGetValue(literal, out string? label))
                return label;

            label = $"str_{stringLiterals.Count}";
            stringLabels[literal] = label;
            stringLiterals.Add(literal);
            return label;
        }

        private string ObtenerEtiquetaFlotante(string literal)
        {
            if (floatLabels.TryGetValue(literal, out string? label))
                return label;

            label = $"flt_{floatConstants.Count}";
            floatLabels[literal] = label;
            floatConstants.Add((label, literal));
            return label;
        }

        private static bool EsCadenaLiteral(string s) =>
            s.Length >= 2 && s.StartsWith('"') && s.EndsWith('"');

        private static bool EsLiteralBooleano(string s) => EsLiteralBooleano(s, out _);

        private static bool EsLiteralBooleano(string s, out long value)
        {
            if (s.Equals("true", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("verdadero", StringComparison.OrdinalIgnoreCase))
            {
                value = 1;
                return true;
            }

            if (s.Equals("false", StringComparison.OrdinalIgnoreCase) ||
                s.Equals("falso", StringComparison.OrdinalIgnoreCase))
            {
                value = 0;
                return true;
            }

            value = 0;
            return false;
        }

        private static bool EsLiteralEntero(string s) => EsLiteralEntero(s, out _);

        private static bool EsLiteralEntero(string s, out long value) =>
            long.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out value);

        private static bool EsLiteralFlotante(string s) =>
            !EsLiteralEntero(s) &&
            double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out _);

        private static string FormatearCadenaNasm(string literalConComillas)
        {
            string contenido = literalConComillas.Length >= 2
                ? literalConComillas[1..^1]
                : literalConComillas;

            var sb = new StringBuilder();
            bool enComillas = false;

            void CerrarComillas()
            {
                if (enComillas)
                {
                    sb.Append('"');
                    enComillas = false;
                }
            }

            void AgregarSeparador()
            {
                if (sb.Length > 0)
                    sb.Append(", ");
            }

            for (int i = 0; i < contenido.Length; i++)
            {
                char c = contenido[i];
                if (c == '\\' && i + 1 < contenido.Length)
                {
                    char next = contenido[i + 1];
                    if (next == 'n')
                    {
                        CerrarComillas();
                        AgregarSeparador();
                        sb.Append("10");
                        i++;
                        continue;
                    }
                    if (next == 't')
                    {
                        CerrarComillas();
                        AgregarSeparador();
                        sb.Append("9");
                        i++;
                        continue;
                    }
                }

                if (c < 32 || c == '"' || c > 126)
                {
                    CerrarComillas();
                    AgregarSeparador();
                    sb.Append((int)c);
                    continue;
                }

                if (!enComillas)
                {
                    AgregarSeparador();
                    sb.Append('"');
                    enComillas = true;
                }
                sb.Append(c);
            }

            CerrarComillas();
            AgregarSeparador();
            sb.Append('0');
            return sb.ToString();
        }

        private string EnsamblarDocumento()
        {
            var sb = new StringBuilder();
            sb.AppendLine($"; ============================================================================");
            sb.AppendLine($"; Código objeto ensamblador NASM x86-64 (Windows 11 / win64 ABI)");
            sb.AppendLine($"; Programa: {programName}");
            sb.AppendLine($"; Generado por BananaCompiler");
            sb.AppendLine($"; ============================================================================");
            sb.AppendLine("default rel");
            sb.AppendLine("bits 64");
            sb.AppendLine();

            // Externos requeridos según las instrucciones usadas
            var externs = new List<string> { "exit" };
            if (usesPrintf) externs.Add("printf");
            if (usesScanf) externs.Add("scanf");
            if (usesRand)
            {
                externs.Add("rand");
                externs.Add("srand");
                externs.Add("time");
            }
            if (usesSystem) externs.Add("system");

            sb.AppendLine("section .data");
            if (usesPrintf)
            {
                sb.AppendLine("    fmt_int    db \"%lld\", 10, 0");
                sb.AppendLine("    fmt_str    db \"%s\", 10, 0");
            }
            if (usesFloatFmt)
                sb.AppendLine("    fmt_float  db \"%g\", 10, 0");
            if (usesScanf)
                sb.AppendLine("    fmt_read   db \"%lld\", 0");
            if (usesMove)
                sb.AppendLine("    fmt_move   db 27, \"[%lld;%lldH\", 0");
            if (usesSystem)
                sb.AppendLine("    cmd_cls    db \"cls\", 0");

            for (int i = 0; i < stringLiterals.Count; i++)
                sb.AppendLine($"    str_{i}      db {FormatearCadenaNasm(stringLiterals[i])}");

            foreach ((string label, string literal) in floatConstants)
                sb.AppendLine($"    {label}      dq {literal}");

            if (!usesPrintf && !usesScanf && !usesMove && !usesSystem && stringLiterals.Count == 0 && floatConstants.Count == 0)
                sb.AppendLine("    ; Sin constantes en .data");

            sb.AppendLine();
            sb.AppendLine("section .bss");
            foreach (string v in variables)
                sb.AppendLine($"    {NombreMemoria(v),-14} resq 1");
            foreach (string t in temporales)
                sb.AppendLine($"    {NombreMemoria(t),-14} resq 1");
            if (variables.Count == 0 && temporales.Count == 0)
                sb.AppendLine("    ; Sin variables ni temporales en .bss");

            sb.AppendLine();
            sb.AppendLine("section .text");
            sb.AppendLine("    global main");
            sb.AppendLine($"    extern {string.Join(", ", externs)}");
            sb.AppendLine();
            sb.AppendLine("main:");
            sb.AppendLine("    push rbp");
            sb.AppendLine("    mov rbp, rsp");
            sb.AppendLine("    sub rsp, 32          ; Shadow space obligatorio (Microsoft x64 ABI)");
            if (usesRand)
            {
                sb.AppendLine("    xor ecx, ecx");
                sb.AppendLine("    call time");
                sb.AppendLine("    mov ecx, eax");
                sb.AppendLine("    call srand");
            }
            sb.AppendLine();

            foreach (string line in textLines)
                sb.AppendLine(line);

            sb.AppendLine();
            sb.AppendLine("    xor ecx, ecx");
            sb.AppendLine("    call exit");

            foreach (List<string> fnLines in compiledFunctions)
            {
                sb.AppendLine();
                foreach (string line in fnLines)
                    sb.AppendLine(line);
            }

            if (usesPow)
            {
                sb.AppendLine();
                sb.AppendLine("; Helper: potencia entera RCX ^ RDX -> RAX");
                sb.AppendLine("__banana_pow:");
                sb.AppendLine("    mov rax, 1");
                sb.AppendLine("    cmp rdx, 0");
                sb.AppendLine("    jle .pow_done");
                sb.AppendLine(".pow_loop:");
                sb.AppendLine("    imul rax, rcx");
                sb.AppendLine("    dec rdx");
                sb.AppendLine("    jg .pow_loop");
                sb.AppendLine(".pow_done:");
                sb.AppendLine("    ret");
            }

            return sb.ToString();
        }
    }
}
