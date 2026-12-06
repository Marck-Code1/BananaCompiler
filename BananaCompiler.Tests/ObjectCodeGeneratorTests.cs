using BananaCompiler.CodeGen;
using BananaCompiler.Lexer;
using BananaCompiler.Models;
using BananaCompiler.Optimizer;
using BananaCompiler.Parser;
using Xunit;

namespace BananaCompiler.Tests;

/// <summary>
/// Verifica que ObjectCodeGenerator traduzca cuádruplos y tabla de símbolos
/// a ensamblador NASM x86-64 (win64 ABI) de forma consistente para todos los
/// programas válidos y construcciones del lenguaje.
/// </summary>
public sealed class ObjectCodeGeneratorTests
{
    private static ParseResult Parse(string code)
    {
        var lexer = new LexicalAnalyzer(SqliteTransitionTableSource.Load(Path.Combine(AppContext.BaseDirectory, "data.db")));
        IReadOnlyList<Token> tokens = lexer.Tokenize(code);
        Assert.DoesNotContain(tokens, token => token.Kind == TokenKinds.Error);
        return new TopDownParser(tokens).Parse();
    }

    [Fact]
    public void ObjectCode_TodosLosProgramasValidosGeneranEncabezadoWin64()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Samples", "Valid");
        string[] samples = Directory.GetFiles(directory, "*.banana");
        Assert.NotEmpty(samples);

        foreach (string sample in samples)
        {
            ParseResult parse = Parse(File.ReadAllText(sample));
            Assert.True(parse.Success, $"Falló el sample {Path.GetFileName(sample)}");

            IReadOnlyList<Cuadruplo> quads = CuadruplosGenerator.Generar(parse.SyntaxTree);
            ObjectCodeResult obj = ObjectCodeGenerator.Generar(
                quads,
                parse.ScopedSymbols,
                Path.GetFileNameWithoutExtension(sample));

            Assert.Contains("default rel", obj.AssemblyCode);
            Assert.Contains("bits 64", obj.AssemblyCode);
            Assert.Contains("section .data", obj.AssemblyCode);
            Assert.Contains("section .bss", obj.AssemblyCode);
            Assert.Contains("section .text", obj.AssemblyCode);
            Assert.Contains("global main", obj.AssemblyCode);
            Assert.Contains("sub rsp, 32", obj.AssemblyCode);
            Assert.Contains("call exit", obj.AssemblyCode);
        }
    }

    [Fact]
    public void ObjectCode_AritmeticaYWriteGeneranInstruccionesNasm()
    {
        IReadOnlyList<Cuadruplo> quads =
        [
            new Cuadruplo("+", "2", "3", "T1"),
            new Cuadruplo("=", "T1", "", "x"),
            new Cuadruplo("write", "x", "_", "_")
        ];

        ObjectCodeResult obj = ObjectCodeGenerator.Generar(quads, programName: "SumaTest");

        Assert.Contains("v_x", obj.AssemblyCode);
        Assert.Contains("t_T1", obj.AssemblyCode);
        Assert.Contains("add rax, rbx", obj.AssemblyCode);
        Assert.Contains("extern exit, printf", obj.AssemblyCode);
        Assert.Contains("call printf", obj.AssemblyCode);
        Assert.Contains("x", obj.Variables);
        Assert.Contains("T1", obj.Temporales);
    }

    [Fact]
    public void ObjectCode_FlujoDeControlGeneraEtiquetasYSaltos()
    {
        IReadOnlyList<Cuadruplo> quads =
        [
            new Cuadruplo("label", "_", "_", "L1"),
            new Cuadruplo("<", "i", "5", "T1"),
            new Cuadruplo("ifFalse", "T1", "_", "L2"),
            new Cuadruplo("goto", "_", "_", "L1"),
            new Cuadruplo("label", "_", "_", "L2")
        ];

        ObjectCodeResult obj = ObjectCodeGenerator.Generar(quads);

        Assert.Contains("L1:", obj.AssemblyCode);
        Assert.Contains("L2:", obj.AssemblyCode);
        Assert.Contains("cmp rax, rbx", obj.AssemblyCode);
        Assert.Contains("setl al", obj.AssemblyCode);
        Assert.Contains("je L2", obj.AssemblyCode);
        Assert.Contains("jmp L1", obj.AssemblyCode);
    }

    [Fact]
    public void ObjectCode_InstruccionesBananaMapeanExternosWin64()
    {
        IReadOnlyList<Cuadruplo> quads =
        [
            new Cuadruplo("read", "_", "_", "n"),
            new Cuadruplo("rand", "10", "_", "r"),
            new Cuadruplo("move", "5", "3", "_"),
            new Cuadruplo("clear", "_", "_", "_"),
            new Cuadruplo("write", "\"hola\"", "_", "_")
        ];

        ObjectCodeResult obj = ObjectCodeGenerator.Generar(quads);

        Assert.Contains("extern exit, printf, scanf, rand, srand, time, system", obj.AssemblyCode);
        Assert.Contains("call scanf", obj.AssemblyCode);
        Assert.Contains("call rand", obj.AssemblyCode);
        Assert.Contains("fmt_move", obj.AssemblyCode);
        Assert.Contains("call system", obj.AssemblyCode);
        Assert.Contains("\"hola\", 0", obj.AssemblyCode);
    }

    [Fact]
    public void ObjectCode_OptimizadoReduceInstrucciones()
    {
        IReadOnlyList<Cuadruplo> originales =
        [
            new Cuadruplo("+", "2", "3", "T1"),
            new Cuadruplo("*", "T1", "4", "T2"),
            new Cuadruplo("=", "T2", "", "res"),
            new Cuadruplo("write", "res", "_", "_")
        ];

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(originales);
        ObjectCodeResult asmOriginal = ObjectCodeGenerator.Generar(originales);
        ObjectCodeResult asmOptimizado = ObjectCodeGenerator.Generar(opt.OptimizedCuadruplos);

        Assert.True(asmOptimizado.InstructionCount < asmOriginal.InstructionCount,
            $"Se esperaba menos instrucciones optimizadas ({asmOptimizado.InstructionCount}) que originales ({asmOriginal.InstructionCount}).");
    }

    [Fact]
    public void NativeBuildService_SanitizeProgramName_LimpiaCaracteresInvalidos()
    {
        Assert.Equal("Mi_App_1", NativeBuildService.SanitizeProgramName("  Mi App:1  "));
        Assert.Equal("ProgramaBanana", NativeBuildService.SanitizeProgramName("   "));
    }
}
