using System.Globalization;
using BananaCompiler.Parser;

namespace BananaCompiler.Optimizer;

/// <summary>
/// Herramienta de análisis de flujo de control (CFG) y flujo de datos iterativo (3.2.3).
/// Particiona los cuádruplos en bloques básicos, construye el grafo de sucesores/predecesores,
/// detecta ciclos naturales y calcula conjuntos de variables vivas (USE, DEF, IN, OUT).
/// </summary>
public static class ControlFlowAnalyzer
{
    public static IReadOnlyList<BasicBlock> Analizar(IReadOnlyList<Cuadruplo> cuadruplos)
    {
        if (cuadruplos.Count == 0)
            return [];

        var lideres = new SortedSet<int> { 0 };
        var etiquetaABloque = new Dictionary<string, int>(StringComparer.Ordinal);

        for (int i = 0; i < cuadruplos.Count; i++)
        {
            Cuadruplo q = cuadruplos[i];
            if (q.Op is "label" or "func_begin")
                lideres.Add(i);

            if (q.Op is "goto" or "ifFalse" or "ifTrue" or "func_end" && i + 1 < cuadruplos.Count)
                lideres.Add(i + 1);
        }

        List<int> inicios = [.. lideres];
        var rangos = new List<(int Inicio, int Fin)>(inicios.Count);
        for (int b = 0; b < inicios.Count; b++)
        {
            int inicio = inicios[b];
            int fin = b + 1 < inicios.Count ? inicios[b + 1] - 1 : cuadruplos.Count - 1;
            rangos.Add((inicio, fin));
            if (cuadruplos[inicio].Op == "label" && !string.IsNullOrEmpty(cuadruplos[inicio].Resultado))
                etiquetaABloque[cuadruplos[inicio].Resultado] = b;
        }

        int n = rangos.Count;
        var sucesores = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();
        var predecesores = Enumerable.Range(0, n).Select(_ => new List<int>()).ToArray();

        for (int b = 0; b < n; b++)
        {
            Cuadruplo ultima = cuadruplos[rangos[b].Fin];
            if (ultima.Op == "goto")
            {
                if (etiquetaABloque.TryGetValue(ultima.Resultado, out int destino))
                    AgregarArista(b, destino, sucesores, predecesores);
            }
            else if (ultima.Op is "ifFalse" or "ifTrue")
            {
                if (etiquetaABloque.TryGetValue(ultima.Resultado, out int destino))
                    AgregarArista(b, destino, sucesores, predecesores);
                if (b + 1 < n)
                    AgregarArista(b, b + 1, sucesores, predecesores);
            }
            else if (ultima.Op == "func_end")
            {
                // El fin de una función no cae al siguiente bloque.
            }
            else if (b + 1 < n)
            {
                AgregarArista(b, b + 1, sucesores, predecesores);
            }
        }

        int[] profundidadCiclo = CalcularProfundidadCiclos(n, sucesores, predecesores);

        var useSets = new HashSet<string>[n];
        var defSets = new HashSet<string>[n];
        var inSets = new HashSet<string>[n];
        var outSets = new HashSet<string>[n];

        for (int b = 0; b < n; b++)
        {
            var use = new HashSet<string>(StringComparer.Ordinal);
            var def = new HashSet<string>(StringComparer.Ordinal);
            (int inicio, int fin) = rangos[b];

            for (int i = inicio; i <= fin; i++)
            {
                Cuadruplo q = cuadruplos[i];
                foreach (string lectura in ObtenerLecturas(q))
                {
                    if (!def.Contains(lectura))
                        use.Add(lectura);
                }
                if (ObtenerEscritura(q) is string escritura)
                    def.Add(escritura);
            }

            useSets[b] = use;
            defSets[b] = def;
            inSets[b] = [];
            outSets[b] = [];
        }

        // Análisis iterativo de flujo de datos hacia atrás (Variables Vivas) hasta punto fijo.
        bool cambio;
        do
        {
            cambio = false;
            for (int b = n - 1; b >= 0; b--)
            {
                var nuevoOut = new HashSet<string>(StringComparer.Ordinal);
                foreach (int succ in sucesores[b])
                    nuevoOut.UnionWith(inSets[succ]);

                var nuevoIn = new HashSet<string>(useSets[b], StringComparer.Ordinal);
                foreach (string v in nuevoOut)
                {
                    if (!defSets[b].Contains(v))
                        nuevoIn.Add(v);
                }

                if (!nuevoOut.SetEquals(outSets[b]) || !nuevoIn.SetEquals(inSets[b]))
                {
                    outSets[b] = nuevoOut;
                    inSets[b] = nuevoIn;
                    cambio = true;
                }
            }
        } while (cambio);

        var resultado = new List<BasicBlock>(n);
        for (int b = 0; b < n; b++)
        {
            (int inicio, int fin) = rangos[b];
            var instrs = new List<Cuadruplo>(fin - inicio + 1);
            for (int i = inicio; i <= fin; i++)
                instrs.Add(cuadruplos[i]);

            resultado.Add(new BasicBlock(
                Id: b,
                Nombre: $"B{b}",
                Inicio: inicio,
                Fin: fin,
                Instrucciones: instrs,
                Sucesores: sucesores[b],
                Predecesores: predecesores[b],
                Use: useSets[b],
                Def: defSets[b],
                In: inSets[b],
                Out: outSets[b],
                ProfundidadCiclo: profundidadCiclo[b]));
        }

        return resultado;
    }

    private static void AgregarArista(int origen, int destino, List<int>[] sucesores, List<int>[] predecesores)
    {
        if (!sucesores[origen].Contains(destino))
            sucesores[origen].Add(destino);
        if (!predecesores[destino].Contains(origen))
            predecesores[destino].Add(origen);
    }

    private static int[] CalcularProfundidadCiclos(int n, List<int>[] sucesores, List<int>[] predecesores)
    {
        var profundidad = new int[n];
        for (int u = 0; u < n; u++)
        {
            foreach (int v in sucesores[u])
            {
                // En código estructurado (while/for/do..while), una arista hacia atrás tiene v <= u.
                if (v <= u)
                {
                    var cuerpo = new HashSet<int> { v, u };
                    var pila = new Stack<int>();
                    if (u != v)
                        pila.Push(u);

                    while (pila.Count > 0)
                    {
                        int actual = pila.Pop();
                        foreach (int pred in predecesores[actual])
                        {
                            if (pred >= v && cuerpo.Add(pred))
                                pila.Push(pred);
                        }
                    }

                    foreach (int bloque in cuerpo)
                        profundidad[bloque]++;
                }
            }
        }
        return profundidad;
    }

    /// <summary>Devuelve los identificadores o temporales leídos por un cuádruplo.</summary>
    public static IEnumerable<string> ObtenerLecturas(Cuadruplo q)
    {
        switch (q.Op)
        {
            case "label":
            case "goto":
            case "clear":
            case "error":
            case "read":
            case "func_begin":
            case "param_def":
            case "func_end":
            case "call":
                yield break;
            case "ifFalse":
            case "ifTrue":
            case "write":
            case "rand":
            case "param":
            case "ret":
                if (EsSimbolo(q.Arg1)) yield return q.Arg1;
                yield break;
            case "move":
                if (EsSimbolo(q.Arg1)) yield return q.Arg1;
                if (EsSimbolo(q.Arg2)) yield return q.Arg2;
                yield break;
            default:
                if (EsSimbolo(q.Arg1)) yield return q.Arg1;
                if (EsSimbolo(q.Arg2)) yield return q.Arg2;
                yield break;
        }
    }

    /// <summary>Devuelve el identificador o temporal escrito por un cuádruplo, si aplica.</summary>
    public static string? ObtenerEscritura(Cuadruplo q)
    {
        if (q.Op is "label" or "goto" or "ifFalse" or "ifTrue" or "write" or "move" or "clear" or "error"
            or "func_begin" or "func_end" or "param" or "ret")
            return null;

        return EsSimbolo(q.Resultado) ? q.Resultado : null;
    }

    /// <summary>Indica si el operando es un identificador o temporal (no vacío, no '_', no literal).</summary>
    public static bool EsSimbolo(string? operando)
    {
        if (string.IsNullOrWhiteSpace(operando) || operando is "_" or "?")
            return false;

        if (operando is "true" or "false")
            return false;

        if (operando.StartsWith('"') || operando.StartsWith('\''))
            return false;

        if (double.TryParse(operando, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
            return false;

        return true;
    }

    /// <summary>Indica si el símbolo corresponde a una variable temporal generada (T1, T2, ...).</summary>
    public static bool EsTemporal(string? operando) =>
        !string.IsNullOrEmpty(operando) &&
        operando.Length >= 2 &&
        operando[0] == 'T' &&
        int.TryParse(operando.AsSpan(1), out _);
}
