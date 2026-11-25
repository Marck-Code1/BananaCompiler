using BananaCompiler.Parser;

namespace BananaCompiler.Optimizer;

/// <summary>
/// Calcula el costo de ejecución estimado (3.2.1): memoria, presión de registros,
/// profundidad de pila y tiempo de ejecución ponderado por anidamiento de ciclos.
/// </summary>
public static class CostAnalyzer
{
    public static ExecutionCost Calcular(
        IReadOnlyList<Cuadruplo> cuadruplos,
        IReadOnlyList<BasicBlock> bloques,
        IReadOnlyList<string>? pCode = null)
    {
        var temporales = new HashSet<string>(StringComparer.Ordinal);
        var variables = new HashSet<string>(StringComparer.Ordinal);
        int accesosMemoria = 0;
        int costoTiempo = 0;

        var profundidadPorIndice = new int[cuadruplos.Count];
        foreach (BasicBlock b in bloques)
        {
            for (int i = b.Inicio; i <= b.Fin && i < profundidadPorIndice.Length; i++)
                profundidadPorIndice[i] = b.ProfundidadCiclo;
        }

        for (int i = 0; i < cuadruplos.Count; i++)
        {
            Cuadruplo q = cuadruplos[i];

            foreach (string lectura in ControlFlowAnalyzer.ObtenerLecturas(q))
            {
                RegistrarSimbolo(lectura, temporales, variables);
                accesosMemoria++;
            }

            if (ControlFlowAnalyzer.ObtenerEscritura(q) is string escritura)
            {
                RegistrarSimbolo(escritura, temporales, variables);
                accesosMemoria++;
            }

            int pesoBase = PesoInstruccion(q.Op);
            int factorCiclo = (int)Math.Pow(10, Math.Min(3, profundidadPorIndice[i]));
            costoTiempo += pesoBase * factorCiclo;
        }

        int presionRegistros = CalcularPresionRegistros(bloques);
        int profundidadPila = pCode is { Count: > 0 }
            ? CalcularProfundidadPilaPCode(pCode)
            : Math.Min(presionRegistros, cuadruplos.Count > 0 ? Math.Max(1, temporales.Count) : 0);

        // Estimación didáctica: 4 bytes por variable, 4 bytes por temporal, 4 bytes por instrucción.
        int bytesMemoria = (variables.Count + temporales.Count + cuadruplos.Count) * 4;

        return new ExecutionCost(
            Instrucciones: cuadruplos.Count,
            Temporales: temporales.Count,
            Variables: variables.Count,
            AccesosMemoria: accesosMemoria,
            BytesMemoriaEstimados: bytesMemoria,
            PresionRegistros: presionRegistros,
            ProfundidadPila: profundidadPila,
            CostoTiempo: costoTiempo);
    }

    private static void RegistrarSimbolo(string simbolo, HashSet<string> temporales, HashSet<string> variables)
    {
        if (ControlFlowAnalyzer.EsTemporal(simbolo))
            temporales.Add(simbolo);
        else
            variables.Add(simbolo);
    }

    private static int PesoInstruccion(string op) => op switch
    {
        "label" => 0,
        "=" => 1,
        "+" or "-" or "<" or ">" or "<=" or ">=" or "==" or "!=" or "&&" or "||" or "!" => 1,
        "goto" or "ifFalse" or "ifTrue" => 2,
        "*" or "/" or "%" => 3,
        "write" or "read" or "rand" or "move" or "clear" => 4,
        "^" => 5,
        _ => 2
    };

    private static int CalcularPresionRegistros(IReadOnlyList<BasicBlock> bloques)
    {
        int maxVivos = 0;
        foreach (BasicBlock b in bloques)
        {
            var vivos = new HashSet<string>(b.Out, StringComparer.Ordinal);
            if (vivos.Count > maxVivos)
                maxVivos = vivos.Count;

            for (int i = b.Instrucciones.Count - 1; i >= 0; i--)
            {
                Cuadruplo q = b.Instrucciones[i];
                if (ControlFlowAnalyzer.ObtenerEscritura(q) is string escritura)
                    vivos.Remove(escritura);
                foreach (string lectura in ControlFlowAnalyzer.ObtenerLecturas(q))
                    vivos.Add(lectura);

                if (vivos.Count > maxVivos)
                    maxVivos = vivos.Count;
            }
        }
        return maxVivos;
    }

    private static int CalcularProfundidadPilaPCode(IReadOnlyList<string> pCode)
    {
        int actual = 0;
        int maximo = 0;

        foreach (string linea in pCode)
        {
            string op = linea.Split(' ', StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
            int delta = op switch
            {
                "LOD" or "LDC" or "LDB" or "LDS" => 1,
                "STO" or "OUT" or "JPC" or "RND" => -1,
                "MOV" => -2,
                "ADD" or "SUB" or "MUL" or "DIV" or "MOD" or "POW"
                    or "EQU" or "NEQ" or "LES" or "LEQ" or "GRT" or "GEQ"
                    or "AND" or "ORR" => -1,
                _ => 0
            };

            actual = Math.Max(0, actual + delta);
            if (actual > maximo)
                maximo = actual;
        }

        return maximo;
    }
}
