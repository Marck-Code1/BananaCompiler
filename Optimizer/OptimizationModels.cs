using BananaCompiler.Parser;

namespace BananaCompiler.Optimizer;

/// <summary>Categorías de optimización cubiertas en la fase 3.1 del compilador.</summary>
public enum OptimizationType
{
    Local,
    Ciclos,
    Global,
    Mirilla
}

/// <summary>Registro individual de una transformación aplicada durante la optimización.</summary>
public sealed record OptimizationAction(
    OptimizationType Tipo,
    string Regla,
    string Descripcion,
    int IndiceOriginal,
    string Antes,
    string Despues);

/// <summary>Bloque básico del Grafo de Flujo de Control (CFG) con conjuntos de flujo de datos.</summary>
public sealed record BasicBlock(
    int Id,
    string Nombre,
    int Inicio,
    int Fin,
    IReadOnlyList<Cuadruplo> Instrucciones,
    IReadOnlyList<int> Sucesores,
    IReadOnlyList<int> Predecesores,
    IReadOnlySet<string> Use,
    IReadOnlySet<string> Def,
    IReadOnlySet<string> In,
    IReadOnlySet<string> Out,
    int ProfundidadCiclo);

/// <summary>Métricas de costo de ejecución (memoria, registros, pilas y tiempo ponderado).</summary>
public sealed record ExecutionCost(
    int Instrucciones,
    int Temporales,
    int Variables,
    int AccesosMemoria,
    int BytesMemoriaEstimados,
    int PresionRegistros,
    int ProfundidadPila,
    int CostoTiempo);

/// <summary>Resultado completo de la fase de optimización y análisis de costos.</summary>
public sealed record OptimizationResult(
    IReadOnlyList<Cuadruplo> OriginalCuadruplos,
    IReadOnlyList<Cuadruplo> OptimizedCuadruplos,
    string OriginalCodigo3D,
    string OptimizedCodigo3D,
    IReadOnlyList<string> OriginalPCode,
    IReadOnlyList<string> OptimizedPCode,
    IReadOnlyList<OptimizationAction> Pasos,
    IReadOnlyList<BasicBlock> BloquesBasicos,
    ExecutionCost CostoOriginal,
    ExecutionCost CostoOptimizado);
