using BananaCompiler.Lexer;
using BananaCompiler.Models;
using BananaCompiler.Optimizer;
using BananaCompiler.Parser;
using Xunit;

namespace BananaCompiler.Tests;

public sealed class CuadruplosOptimizerTests
{
    private static ParseResult Parse(string code)
    {
        var lexer = new LexicalAnalyzer(SqliteTransitionTableSource.Load(Path.Combine(AppContext.BaseDirectory, "data.db")));
        IReadOnlyList<Token> tokens = lexer.Tokenize(code);
        Assert.DoesNotContain(tokens, token => token.Kind == TokenKinds.Error);
        return new TopDownParser(tokens).Parse();
    }

    [Fact]
    public void Locales_PlegadoYSimplificacionAlgebraicaReducenOperaciones()
    {
        string code = """
            start
              x = 0
              read x
              y = x + 0
              z = 15 + 15 * 2 - 10
              w = z * 1
              write y
              write w
            end
            """;
        ParseResult parse = Parse(code);
        Assert.True(parse.Success);

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(parse.SyntaxTree);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Local && p.Regla == "Plegado de constantes");
        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Local && p.Regla == "Reducción algebraica");
        Assert.True(opt.CostoOptimizado.Instrucciones < opt.CostoOriginal.Instrucciones);
        Assert.True(opt.CostoOptimizado.CostoTiempo < opt.CostoOriginal.CostoTiempo);
        Assert.Contains(opt.OptimizedCuadruplos, q => q.Op == "=" && q.Arg1 == "35" && q.Resultado == "z");
    }

    [Fact]
    public void Locales_SubexpresionComunReutilizaCalculoPrevio()
    {
        var entrada = new List<Cuadruplo>
        {
            new("+", "a", "b", "T1"),
            new("+", "a", "b", "T2"),
            new("*", "T1", "T2", "T3"),
            new("=", "T3", "", "r"),
            new("write", "r", "_", "_")
        };

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(entrada);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Local && p.Regla == "Subexpresión común (CSE)");
        Assert.True(opt.OptimizedCuadruplos.Count < entrada.Count);
    }

    [Fact]
    public void Ciclos_ExtraeInvarianteYReducePotencia()
    {
        string code = """
            start
              a = 3
              b = 4
              i = 1
              while i < a + b do
                x = i * 2
                write x
                i = i + 1
              endwhile
            end
            """;
        ParseResult parse = Parse(code);
        Assert.True(parse.Success);

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(parse.SyntaxTree);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Ciclos && p.Regla == "Reducción de potencia");
        Assert.DoesNotContain(opt.OptimizedCuadruplos, q => q.Op == "*");
        Assert.True(opt.CostoOptimizado.CostoTiempo < opt.CostoOriginal.CostoTiempo);
    }

    [Fact]
    public void Ciclos_LICMMueveExpresionInvarianteFueraDelCiclo()
    {
        var entrada = new List<Cuadruplo>
        {
            new("=", "1", "", "i"),
            new("=", "10", "", "a"),
            new("=", "20", "", "b"),
            new("label", "_", "_", "L1"),
            new(">", "i", "5", "T1"),
            new("ifTrue", "T1", "_", "L2"),
            new("+", "a", "b", "T2"),
            new("write", "T2", "_", "_"),
            new("+", "i", "1", "T3"),
            new("=", "T3", "", "i"),
            new("goto", "_", "_", "L1"),
            new("label", "_", "_", "L2"),
        };

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(entrada);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Ciclos && p.Regla.Contains("LICM"));
        Assert.True(opt.CostoOptimizado.CostoTiempo < opt.CostoOriginal.CostoTiempo);
    }

    [Fact]
    public void Globales_EliminaRamaInalcanzableYCodigoMuerto()
    {
        string code = """
            start
              x = 10
              if 2 > 5 then
                write 999
              endif
              write x
            end
            """;
        ParseResult parse = Parse(code);
        Assert.True(parse.Success);

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(parse.SyntaxTree);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Global);
        Assert.DoesNotContain(opt.OptimizedCuadruplos, q => q.Op == "write" && q.Arg1 == "999");
    }

    [Fact]
    public void Mirilla_FusionaTemporalesYEliminaSaltosContiguos()
    {
        var entrada = new List<Cuadruplo>
        {
            new("+", "a", "b", "T1"),
            new("=", "T1", "", "x"),
            new("read", "_", "_", "y"),
            new("=", "y", "", "y"),
            new("goto", "_", "_", "L1"),
            new("label", "_", "_", "L1"),
            new("write", "x", "_", "_"),
            new("write", "y", "_", "_")
        };

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(entrada);

        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Mirilla && p.Regla == "Fusión de temporal en mirilla");
        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Mirilla && p.Regla == "Autoasignación redundante");
        Assert.Contains(opt.Pasos, p => p.Tipo == OptimizationType.Mirilla && p.Regla == "Salto a etiqueta contigua");
        Assert.Equal(4, opt.OptimizedCuadruplos.Count);
    }

    [Fact]
    public void FlujoDeDatos_CalculaBloquesBasicosYVariablesVivas()
    {
        var entrada = new List<Cuadruplo>
        {
            new("=", "1", "", "x"),
            new("label", "_", "_", "L1"),
            new("<", "x", "10", "T1"),
            new("ifFalse", "T1", "_", "L2"),
            new("write", "x", "_", "_"),
            new("+", "x", "1", "T2"),
            new("=", "T2", "", "x"),
            new("goto", "_", "_", "L1"),
            new("label", "_", "_", "L2")
        };

        IReadOnlyList<BasicBlock> bloques = ControlFlowAnalyzer.Analizar(entrada);

        Assert.True(bloques.Count >= 3);
        Assert.Contains(bloques, b => b.ProfundidadCiclo >= 1);
        Assert.Contains("x", bloques[1].In);
    }

    [Fact]
    public void TodosLosProgramasValidos_OptimizanConEtiquetasConsistentes()
    {
        string directory = Path.Combine(AppContext.BaseDirectory, "Samples", "Valid");
        string[] samples = Directory.GetFiles(directory, "*.banana");
        Assert.NotEmpty(samples);

        foreach (string sample in samples)
        {
            ParseResult parse = Parse(File.ReadAllText(sample));
            Assert.True(parse.Success);

            OptimizationResult opt = CuadruplosOptimizer.Optimizar(parse.SyntaxTree);

            HashSet<string> referenciadas = opt.OptimizedCuadruplos
                .Where(q => q.Op is "goto" or "ifFalse" or "ifTrue")
                .Select(q => q.Resultado)
                .ToHashSet();
            HashSet<string> definidas = opt.OptimizedCuadruplos
                .Where(q => q.Op == "label")
                .Select(q => q.Resultado)
                .ToHashSet();

            Assert.Equal(referenciadas, definidas);
            Assert.True(opt.CostoOptimizado.CostoTiempo <= opt.CostoOriginal.CostoTiempo,
                $"La optimización no debe empeorar el costo en {Path.GetFileName(sample)}");
        }
    }
}
