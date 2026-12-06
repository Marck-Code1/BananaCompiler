using BananaCompiler.CodeGen;
using BananaCompiler.Lexer;
using BananaCompiler.Models;
using BananaCompiler.Optimizer;
using BananaCompiler.Parser;
using Xunit;

namespace BananaCompiler.Tests;

/// <summary>
/// Verifica el soporte completo de funciones (func/endfunc/return y llamadas con
/// paréntesis) en léxico, parser, semántica, representaciones intermedias,
/// optimizador y generación de código objeto NASM x86-64.
/// </summary>
public sealed class FunctionSupportTests
{
    private static TransitionTable LoadTable() =>
        SqliteTransitionTableSource.Load(Path.Combine(AppContext.BaseDirectory, "data.db"));

    private static ParseResult Parse(string code)
    {
        var lexer = new LexicalAnalyzer(LoadTable());
        IReadOnlyList<Token> tokens = lexer.Tokenize(code, includeEndOfFile: true);
        Assert.DoesNotContain(tokens, t => t.Kind == TokenKinds.Error);
        return new TopDownParser(tokens).Parse();
    }

    [Fact]
    public void Lexer_ReconocePalabrasReservadasDeFuncionesSinModificarSqlite()
    {
        var lexer = new LexicalAnalyzer(LoadTable());
        List<Token> tokens = lexer.Tokenize("func sumar(a, b)\n  return a + b\nendfunc");

        Assert.Contains(tokens, t => t.Kind == TokenKinds.Func && t.Lexeme == "func");
        Assert.Contains(tokens, t => t.Kind == TokenKinds.Return && t.Lexeme == "return");
        Assert.Contains(tokens, t => t.Kind == TokenKinds.EndFunc && t.Lexeme == "endfunc");
        Assert.Contains(tokens, t => t.Kind == TokenKinds.Identifier && t.Lexeme == "sumar");
    }

    [Fact]
    public void Parser_FuncionConParametrosYRetornoEnExpresionCompilaYAislaAmbitos()
    {
        string code = """
            func sumar(a, b)
              total = a + b
              return total
            endfunc

            start
              res = sumar(2, 3) + 1
              write res
            end
            """;

        ParseResult result = Parse(code);

        Assert.True(result.Success);
        Assert.Contains(result.ScopedSymbols, s => s.Name == "a" && s.Scope == "global > func sumar");
        Assert.Contains(result.ScopedSymbols, s => s.Name == "b" && s.Scope == "global > func sumar");
        Assert.Contains(result.ScopedSymbols, s => s.Name == "total" && s.Scope == "global > func sumar");
        Assert.Contains(result.ScopedSymbols, s => s.Name == "res" && s.Scope == "global");
    }

    [Fact]
    public void Parser_RecursionYLlamadaComoSentenciaFuncionan()
    {
        string code = """
            func factorial(n)
              if n <= 1 then
                return 1
              endif
              return n * factorial(n - 1)
            endfunc

            func saludar()
              write "hola"
            endfunc

            start
              saludar()
              f = factorial(5)
              write f
            end
            """;

        ParseResult result = Parse(code);
        Assert.True(result.Success);
    }

    [Fact]
    public void Parser_ReportaErroresSemanticosDeFunciones()
    {
        string code = """
            func duplicar(x)
              return x * 2
            endfunc

            func duplicar(y)
              return y * 2
            endfunc

            start
              a = noExiste(1)
              b = duplicar(1, 2)
              return 5
            end
            """;

        ParseResult result = Parse(code);

        Assert.False(result.Success);
        Assert.Contains(result.SemanticErrors, e => e.Code == "SEM_DUPLICATE_FUNCTION");
        Assert.Contains(result.SemanticErrors, e => e.Code == "SEM_UNDECLARED_FUNCTION");
        Assert.Contains(result.SemanticErrors, e => e.Code == "SEM_ARGUMENT_COUNT");
        Assert.Contains(result.SemanticErrors, e => e.Code == "SEM_RETURN_OUTSIDE_FUNCTION");
    }

    [Fact]
    public void GeneradoresYOptimizador_PreservanFuncionesYGeneranNasmConStackFrame()
    {
        string code = """
            func doble(x)
              return x * 2
            endfunc

            start
              y = doble(7)
              write y
            end
            """;

        ParseResult parse = Parse(code);
        Assert.True(parse.Success);

        string prefija = NotacionesGenerator.Prefija(parse.SyntaxTree);
        string infija = NotacionesGenerator.Infija(parse.SyntaxTree);
        string postfija = NotacionesGenerator.Postfija(parse.SyntaxTree);
        Assert.Contains("func doble(x)", prefija);
        Assert.Contains("doble(7)", infija);
        Assert.Contains("7 doble call", postfija);

        IReadOnlyList<Triplo> triplos = TriplosGenerator.Generar(parse.SyntaxTree);
        Assert.Contains(triplos, t => t.Operador == "func_begin" && t.Arg1 == "doble");
        Assert.Contains(triplos, t => t.Operador == "call" && t.Arg1 == "doble");

        IReadOnlyList<string> pcode = PCodeGenerator.Generar(parse.SyntaxTree!);
        Assert.Contains("FUNC doble:", pcode);
        Assert.Contains("CAL doble, 1", pcode);
        Assert.Contains("RET", pcode);

        OptimizationResult opt = CuadruplosOptimizer.Optimizar(parse.SyntaxTree);
        Assert.Contains(opt.OptimizedCuadruplos, q => q.Op == "func_begin" && q.Resultado == "doble");
        Assert.Contains(opt.OptimizedCuadruplos, q => q.Op == "call" && q.Arg1 == "doble");

        ObjectCodeResult asm = ObjectCodeGenerator.Generar(opt.OptimizedCuadruplos, parse.ScopedSymbols, "TestFunc");
        Assert.Contains("fn_doble:", asm.AssemblyCode);
        Assert.Contains("call fn_doble", asm.AssemblyCode);
        Assert.Contains("[rbp - 8]", asm.AssemblyCode);
        Assert.Contains("ret", asm.AssemblyCode);
    }
}
