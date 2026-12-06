using System.Globalization;
using BananaCompiler.Parser;

namespace BananaCompiler.Optimizer;

/// <summary>
/// Motor de optimización de código intermedio (cuádruplos y código P).
/// Implementa las 4 categorías de la fase 3.1: Locales, Ciclos, Globales y Mirilla,
/// apoyándose en ControlFlowAnalyzer (3.2.3) y CostAnalyzer (3.2.1 - 3.2.2).
/// </summary>
public static class CuadruplosOptimizer
{
    public static OptimizationResult Optimizar(SyntaxNode? root)
    {
        IReadOnlyList<Cuadruplo> originales = CuadruplosGenerator.Generar(root);
        IReadOnlyList<string> pCodeOriginal = root is null ? [] : PCodeGenerator.Generar(root);
        return Optimizar(originales, pCodeOriginal);
    }

    public static OptimizationResult Optimizar(
        IReadOnlyList<Cuadruplo> originales,
        IReadOnlyList<string>? pCodeOriginal = null)
    {
        IReadOnlyList<string> pCodeBase = pCodeOriginal ?? [];
        var pasos = new List<OptimizationAction>();
        List<Cuadruplo> actual = [.. originales];

        // Se ejecutan rondas iterativas hasta alcanzar punto fijo (máx. 4 pasadas)
        // para que una optimización habilite oportunidades en las siguientes.
        for (int ronda = 0; ronda < 4; ronda++)
        {
            int pasosAntes = pasos.Count;

            actual = OptimizarLocal(actual, pasos);
            actual = OptimizarCiclos(actual, pasos);
            actual = OptimizarGlobal(actual, pasos);
            actual = OptimizarMirilla(actual, pasos);

            if (pasos.Count == pasosAntes)
                break;
        }

        IReadOnlyList<string> pCodeOptimizado = OptimizarCodigoP(pCodeBase);

        IReadOnlyList<BasicBlock> bloquesOriginales = ControlFlowAnalyzer.Analizar(originales);
        IReadOnlyList<BasicBlock> bloquesOptimizados = ControlFlowAnalyzer.Analizar(actual);

        ExecutionCost costoOriginal = CostAnalyzer.Calcular(originales, bloquesOriginales, pCodeBase);
        ExecutionCost costoOptimizado = CostAnalyzer.Calcular(actual, bloquesOptimizados, pCodeOptimizado);

        return new OptimizationResult(
            OriginalCuadruplos: originales,
            OptimizedCuadruplos: actual,
            OriginalCodigo3D: CuadruplosGenerator.Codigo3D(originales),
            OptimizedCodigo3D: CuadruplosGenerator.Codigo3D(actual),
            OriginalPCode: pCodeBase,
            OptimizedPCode: pCodeOptimizado,
            Pasos: pasos,
            BloquesBasicos: bloquesOptimizados,
            CostoOriginal: costoOriginal,
            CostoOptimizado: costoOptimizado);
    }

    // -------------------------------------------------------------------
    // 3.1.1 OPTIMIZACIONES LOCALES (dentro de cada bloque básico)
    // -------------------------------------------------------------------
    private static List<Cuadruplo> OptimizarLocal(List<Cuadruplo> entrada, List<OptimizationAction> pasos)
    {
        if (entrada.Count == 0)
            return entrada;

        IReadOnlyList<BasicBlock> bloques = ControlFlowAnalyzer.Analizar(entrada);
        var salida = new List<Cuadruplo>(entrada.Count);

        foreach (BasicBlock bloque in bloques)
        {
            var copias = new Dictionary<string, string>(StringComparer.Ordinal);
            var expresiones = new Dictionary<string, string>(StringComparer.Ordinal);

            for (int offset = 0; offset < bloque.Instrucciones.Count; offset++)
            {
                int idx = bloque.Inicio + offset;
                Cuadruplo q = bloque.Instrucciones[offset];
                Cuadruplo original = q;

                // 1) Propagación de copias local
                q = AplicarCopias(q, copias);
                if (q != original)
                {
                    Registrar(pasos, OptimizationType.Local, "Propagación de copias",
                        $"Se sustituye operando copiado en {bloque.Nombre}.", idx, original, q);
                }

                // 2) Plegado de constantes y reducción algebraica
                Cuadruplo simplificado = SimplificarExpresion(q);
                if (simplificado != q)
                {
                    string regla = EsLiteral(q.Arg1) && (string.IsNullOrEmpty(q.Arg2) || q.Arg2 == "_" || EsLiteral(q.Arg2))
                        ? "Plegado de constantes"
                        : "Reducción algebraica";
                    Registrar(pasos, OptimizationType.Local, regla,
                        $"Evaluación o simplificación local en {bloque.Nombre}.", idx, q, simplificado);
                    q = simplificado;
                }

                string? escrito = ControlFlowAnalyzer.ObtenerEscritura(q);
                if (escrito is not null)
                    InvalidarSimbolo(escrito, copias, expresiones);

                // 3) Eliminación de subexpresiones comunes locales (CSE)
                if (EsOperacionPura(q.Op) && q.Op != "=")
                {
                    string clave = ClaveExpresion(q.Op, q.Arg1, q.Arg2);
                    if (expresiones.TryGetValue(clave, out string? previo))
                    {
                        var cse = new Cuadruplo("=", previo, "", q.Resultado);
                        Registrar(pasos, OptimizationType.Local, "Subexpresión común (CSE)",
                            $"Reutiliza '{previo}' en lugar de recalcular '{Formatear(q)}'.", idx, q, cse);
                        q = cse;
                    }
                    else if (!string.Equals(q.Resultado, q.Arg1, StringComparison.Ordinal) &&
                             !string.Equals(q.Resultado, q.Arg2, StringComparison.Ordinal))
                    {
                        expresiones[clave] = q.Resultado;
                    }
                }

                // Actualizar tabla de copias tras escritura
                if (escrito is not null && q.Op == "=" && !string.Equals(q.Arg1, escrito, StringComparison.Ordinal))
                    copias[escrito] = q.Arg1;

                salida.Add(q);
            }
        }

        return salida;
    }

    // -------------------------------------------------------------------
    // 3.1.2 OPTIMIZACIONES DE CICLOS (LICM y reducción de potencia)
    // -------------------------------------------------------------------
    private static List<Cuadruplo> OptimizarCiclos(List<Cuadruplo> entrada, List<OptimizationAction> pasos)
    {
        if (entrada.Count == 0)
            return entrada;

        List<Cuadruplo> actual = [.. entrada];
        IReadOnlyList<BasicBlock> bloques = ControlFlowAnalyzer.Analizar(actual);

        // Reducción de potencia dentro de bloques pertenecientes a ciclos
        for (int b = 0; b < bloques.Count; b++)
        {
            if (bloques[b].ProfundidadCiclo <= 0)
                continue;

            for (int i = bloques[b].Inicio; i <= bloques[b].Fin; i++)
            {
                Cuadruplo q = actual[i];
                Cuadruplo? reducido = ReducirPotencia(q);
                if (reducido is not null && reducido != q)
                {
                    Registrar(pasos, OptimizationType.Ciclos, "Reducción de potencia",
                        $"Reemplaza operación costosa dentro de ciclo ({bloques[b].Nombre}).", i, q, reducido);
                    actual[i] = reducido;
                }
            }
        }

        // Movimiento de código invariante de ciclo (LICM)
        bloques = ControlFlowAnalyzer.Analizar(actual);
        var insercionesPreheader = new Dictionary<int, List<Cuadruplo>>();
        var indicesAEliminar = new HashSet<int>();

        for (int u = 0; u < bloques.Count; u++)
        {
            foreach (int v in bloques[u].Sucesores)
            {
                if (v > u)
                    continue;

                int inicioCiclo = bloques[v].Inicio;
                int finCiclo = bloques[u].Fin;

                var escritasEnCiclo = new HashSet<string>(StringComparer.Ordinal);
                var conteoDefiniciones = new Dictionary<string, int>(StringComparer.Ordinal);
                for (int i = inicioCiclo; i <= finCiclo; i++)
                {
                    if (ControlFlowAnalyzer.ObtenerEscritura(actual[i]) is string w)
                    {
                        escritasEnCiclo.Add(w);
                        conteoDefiniciones[w] = conteoDefiniciones.GetValueOrDefault(w) + 1;
                    }
                }

                for (int i = inicioCiclo; i <= finCiclo; i++)
                {
                    if (indicesAEliminar.Contains(i))
                        continue;

                    Cuadruplo q = actual[i];
                    if (!EsOperacionPura(q.Op) || q.Op == "=")
                        continue;

                    // Solo extraemos temporales puros con definición única en el ciclo
                    // cuyos operandos no cambian dentro del ciclo.
                    if (!ControlFlowAnalyzer.EsTemporal(q.Resultado))
                        continue;
                    if (conteoDefiniciones.GetValueOrDefault(q.Resultado) != 1)
                        continue;

                    bool operandosInvariantes = true;
                    foreach (string lectura in ControlFlowAnalyzer.ObtenerLecturas(q))
                    {
                        if (escritasEnCiclo.Contains(lectura))
                        {
                            operandosInvariantes = false;
                            break;
                        }
                    }

                    if (!operandosInvariantes)
                        continue;

                    if (!insercionesPreheader.TryGetValue(inicioCiclo, out List<Cuadruplo>? lista))
                    {
                        lista = [];
                        insercionesPreheader[inicioCiclo] = lista;
                    }
                    lista.Add(q);
                    indicesAEliminar.Add(i);

                    Registrar(pasos, OptimizationType.Ciclos, "Movimiento de código invariante (LICM)",
                        $"Extrae cálculo invariante '{Formatear(q)}' antes de la etiqueta de inicio del ciclo.",
                        i, Formatear(q), $"[pre-ciclo] {Formatear(q)}");
                }
            }
        }

        if (indicesAEliminar.Count == 0)
            return actual;

        var resultado = new List<Cuadruplo>(actual.Count);
        for (int i = 0; i < actual.Count; i++)
        {
            if (insercionesPreheader.TryGetValue(i, out List<Cuadruplo>? pre))
                resultado.AddRange(pre);
            if (!indicesAEliminar.Contains(i))
                resultado.Add(actual[i]);
        }

        return resultado;
    }

    // -------------------------------------------------------------------
    // 3.1.3 OPTIMIZACIONES GLOBALES (CFG, constantes globales y código muerto)
    // -------------------------------------------------------------------
    private static List<Cuadruplo> OptimizarGlobal(List<Cuadruplo> entrada, List<OptimizationAction> pasos)
    {
        if (entrada.Count == 0)
            return entrada;

        List<Cuadruplo> actual = [.. entrada];

        // 1) Plegado de saltos condicionales con condición constante
        for (int i = actual.Count - 1; i >= 0; i--)
        {
            Cuadruplo q = actual[i];
            if (q.Op == "ifFalse" && q.Arg1 is "true" or "false")
            {
                if (q.Arg1 == "true")
                {
                    Registrar(pasos, OptimizationType.Global, "Eliminación de salto constante",
                        "La condición siempre es verdadera; el salto ifFalse nunca se toma.", i, Formatear(q), "(eliminado)");
                    actual.RemoveAt(i);
                }
                else
                {
                    var salto = new Cuadruplo("goto", "_", "_", q.Resultado);
                    Registrar(pasos, OptimizationType.Global, "Simplificación de salto constante",
                        "La condición siempre es falsa; ifFalse se convierte en goto incondicional.", i, q, salto);
                    actual[i] = salto;
                }
            }
            else if (q.Op == "ifTrue" && q.Arg1 is "true" or "false")
            {
                if (q.Arg1 == "false")
                {
                    Registrar(pasos, OptimizationType.Global, "Eliminación de salto constante",
                        "La condición siempre es falsa; el salto ifTrue nunca se toma.", i, Formatear(q), "(eliminado)");
                    actual.RemoveAt(i);
                }
                else
                {
                    var salto = new Cuadruplo("goto", "_", "_", q.Resultado);
                    Registrar(pasos, OptimizationType.Global, "Simplificación de salto constante",
                        "La condición siempre es verdadera; ifTrue se convierte en goto incondicional.", i, q, salto);
                    actual[i] = salto;
                }
            }
        }

        // 2) Eliminación de bloques inalcanzables en el CFG
        IReadOnlyList<BasicBlock> bloques = ControlFlowAnalyzer.Analizar(actual);
        if (bloques.Count > 0)
        {
            var alcanzables = new HashSet<int>();
            var cola = new Queue<int>();
            alcanzables.Add(0);
            cola.Enqueue(0);
            for (int b = 0; b < bloques.Count; b++)
            {
                if (bloques[b].Instrucciones.Count == 0)
                    continue;

                if (bloques[b].Instrucciones[0].Op == "func_begin")
                {
                    if (alcanzables.Add(b))
                        cola.Enqueue(b);
                }

                // El bloque inmediatamente posterior a func_end puede ser el inicio de 'main'.
                if (b > 0 && bloques[b - 1].Instrucciones.Count > 0 &&
                    bloques[b - 1].Instrucciones[^1].Op == "func_end")
                {
                    if (alcanzables.Add(b))
                        cola.Enqueue(b);
                }
            }

            while (cola.Count > 0)
            {
                int b = cola.Dequeue();
                foreach (int succ in bloques[b].Sucesores)
                {
                    if (alcanzables.Add(succ))
                        cola.Enqueue(succ);
                }
            }

            if (alcanzables.Count < bloques.Count)
            {
                var filtrado = new List<Cuadruplo>(actual.Count);
                foreach (BasicBlock b in bloques)
                {
                    if (alcanzables.Contains(b.Id))
                    {
                        filtrado.AddRange(b.Instrucciones);
                    }
                    else
                    {
                        for (int k = 0; k < b.Instrucciones.Count; k++)
                        {
                            Registrar(pasos, OptimizationType.Global, "Código inalcanzable",
                                $"Bloque {b.Nombre} no es alcanzable desde el inicio del programa.",
                                b.Inicio + k, Formatear(b.Instrucciones[k]), "(eliminado)");
                        }
                    }
                }
                actual = filtrado;
            }
        }

        // 3) Propagación global de constantes de definición única
        var definiciones = new Dictionary<string, int>(StringComparer.Ordinal);
        var valorUnico = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i < actual.Count; i++)
        {
            Cuadruplo q = actual[i];
            if (ControlFlowAnalyzer.ObtenerEscritura(q) is string w)
            {
                definiciones[w] = definiciones.GetValueOrDefault(w) + 1;
                if (q.Op == "=" && EsLiteral(q.Arg1))
                    valorUnico[w] = q.Arg1;
                else
                    valorUnico.Remove(w);
            }
        }

        var constantesGlobales = valorUnico
            .Where(kv => definiciones.GetValueOrDefault(kv.Key) == 1)
            .ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

        if (constantesGlobales.Count > 0)
        {
            for (int i = 0; i < actual.Count; i++)
            {
                Cuadruplo q = actual[i];
                Cuadruplo propagado = AplicarCopias(q, constantesGlobales);
                if (propagado != q)
                {
                    Registrar(pasos, OptimizationType.Global, "Propagación global de constantes",
                        "Sustituye símbolo de definición única por su valor constante.", i, q, propagado);
                    actual[i] = propagado;
                }
            }
        }

        // 4) Eliminación de código muerto global mediante análisis de variables vivas (IN/OUT)
        bloques = ControlFlowAnalyzer.Analizar(actual);
        if (bloques.Count > 0)
        {
            var indicesMuertos = new HashSet<int>();
            foreach (BasicBlock b in bloques)
            {
                var vivos = new HashSet<string>(b.Out, StringComparer.Ordinal);
                for (int offset = b.Instrucciones.Count - 1; offset >= 0; offset--)
                {
                    int idx = b.Inicio + offset;
                    Cuadruplo q = b.Instrucciones[offset];
                    string? escrito = ControlFlowAnalyzer.ObtenerEscritura(q);

                    bool esEliminable = escrito is not null &&
                                        EsOperacionPura(q.Op) &&
                                        !vivos.Contains(escrito) &&
                                        (ControlFlowAnalyzer.EsTemporal(escrito) || definiciones.GetValueOrDefault(escrito) > 1);

                    if (esEliminable)
                    {
                        indicesMuertos.Add(idx);
                        Registrar(pasos, OptimizationType.Global, "Eliminación de código muerto (DCE)",
                            $"'{escrito}' no está vivo a la salida de esta instrucción.", idx, Formatear(q), "(eliminado)");
                        continue;
                    }

                    if (escrito is not null)
                        vivos.Remove(escrito);
                    foreach (string lectura in ControlFlowAnalyzer.ObtenerLecturas(q))
                        vivos.Add(lectura);
                }
            }

            if (indicesMuertos.Count > 0)
            {
                var sinMuertos = new List<Cuadruplo>(actual.Count - indicesMuertos.Count);
                for (int i = 0; i < actual.Count; i++)
                {
                    if (!indicesMuertos.Contains(i))
                        sinMuertos.Add(actual[i]);
                }
                actual = sinMuertos;
            }
        }

        return actual;
    }

    // -------------------------------------------------------------------
    // 3.1.4 OPTIMIZACIÓN DE MIRILLA (ventana deslizante)
    // -------------------------------------------------------------------
    private static List<Cuadruplo> OptimizarMirilla(List<Cuadruplo> entrada, List<OptimizationAction> pasos)
    {
        if (entrada.Count == 0)
            return entrada;

        List<Cuadruplo> actual = [.. entrada];

        // 1) Fusión de temporal de un solo uso: T1 = expr; x = T1  =>  x = expr
        var conteoUsos = ContarLecturas(actual);
        var fusionado = new List<Cuadruplo>(actual.Count);
        for (int i = 0; i < actual.Count; i++)
        {
            if (i + 1 < actual.Count)
            {
                Cuadruplo primero = actual[i];
                Cuadruplo segundo = actual[i + 1];
                if (EsOperacionPura(primero.Op) &&
                    ControlFlowAnalyzer.EsTemporal(primero.Resultado) &&
                    segundo.Op == "=" &&
                    string.Equals(segundo.Arg1, primero.Resultado, StringComparison.Ordinal) &&
                    conteoUsos.GetValueOrDefault(primero.Resultado) == 1)
                {
                    Cuadruplo combinado = primero with { Resultado = segundo.Resultado };
                    Registrar(pasos, OptimizationType.Mirilla, "Fusión de temporal en mirilla",
                        $"Combina '{Formatear(primero)}' y '{Formatear(segundo)}' eliminando '{primero.Resultado}'.",
                        i, $"{Formatear(primero)}; {Formatear(segundo)}", Formatear(combinado));
                    fusionado.Add(combinado);
                    i++;
                    continue;
                }
            }
            fusionado.Add(actual[i]);
        }
        actual = fusionado;

        // 2) Autoasignaciones redundantes (x = x) y saltos al siguiente renglón (goto L; L:)
        var sinRedundancias = new List<Cuadruplo>(actual.Count);
        for (int i = 0; i < actual.Count; i++)
        {
            Cuadruplo q = actual[i];
            if (q.Op == "=" && string.Equals(q.Arg1, q.Resultado, StringComparison.Ordinal))
            {
                Registrar(pasos, OptimizationType.Mirilla, "Autoasignación redundante",
                    "Elimina asignación identidad.", i, Formatear(q), "(eliminado)");
                continue;
            }

            if (q.Op == "goto" && i + 1 < actual.Count &&
                actual[i + 1].Op == "label" &&
                string.Equals(q.Resultado, actual[i + 1].Resultado, StringComparison.Ordinal))
            {
                Registrar(pasos, OptimizationType.Mirilla, "Salto a etiqueta contigua",
                    $"El salto a {q.Resultado} apunta a la instrucción inmediatamente siguiente.",
                    i, Formatear(q), "(eliminado)");
                continue;
            }

            sinRedundancias.Add(q);
        }
        actual = sinRedundancias;

        // 3) Encadenamiento de saltos (goto L1 donde L1: goto L2 => goto L2)
        var saltoDirecto = new Dictionary<string, string>(StringComparer.Ordinal);
        for (int i = 0; i + 1 < actual.Count; i++)
        {
            if (actual[i].Op == "label" && actual[i + 1].Op == "goto")
                saltoDirecto[actual[i].Resultado] = actual[i + 1].Resultado;
        }

        if (saltoDirecto.Count > 0)
        {
            for (int i = 0; i < actual.Count; i++)
            {
                Cuadruplo q = actual[i];
                if (q.Op is "goto" or "ifFalse" or "ifTrue" &&
                    saltoDirecto.TryGetValue(q.Resultado, out string? destinoFinal) &&
                    !string.Equals(destinoFinal, q.Resultado, StringComparison.Ordinal))
                {
                    Cuadruplo reescrito = q with { Resultado = destinoFinal };
                    Registrar(pasos, OptimizationType.Mirilla, "Encadenamiento de saltos",
                        $"Salta directamente a {destinoFinal} evitando salto intermedio.", i, q, reescrito);
                    actual[i] = reescrito;
                }
            }
        }

        // 4) Eliminación de etiquetas huérfanas
        var etiquetasReferenciadas = actual
            .Where(q => q.Op is "goto" or "ifFalse" or "ifTrue")
            .Select(q => q.Resultado)
            .ToHashSet(StringComparer.Ordinal);

        for (int i = actual.Count - 1; i >= 0; i--)
        {
            if (actual[i].Op == "label" && !etiquetasReferenciadas.Contains(actual[i].Resultado))
            {
                Registrar(pasos, OptimizationType.Mirilla, "Etiqueta sin referencias",
                    $"Elimina etiqueta '{actual[i].Resultado}' no referenciada por ningún salto.",
                    i, Formatear(actual[i]), "(eliminado)");
                actual.RemoveAt(i);
            }
        }

        return actual;
    }

    // -------------------------------------------------------------------
    // Optimización de mirilla sobre Código P
    // -------------------------------------------------------------------
    private static IReadOnlyList<string> OptimizarCodigoP(IReadOnlyList<string> pCode)
    {
        if (pCode.Count == 0)
            return [];

        var lista = new List<string>(pCode.Count);
        for (int i = 0; i < pCode.Count; i++)
        {
            string actual = pCode[i];
            if (actual.StartsWith("JMP ", StringComparison.Ordinal) && i + 1 < pCode.Count)
            {
                string etiqueta = actual[4..].Trim();
                if (pCode[i + 1] == $"LAB {etiqueta}:")
                    continue;
            }
            lista.Add(actual);
        }

        var usadas = new HashSet<string>(StringComparer.Ordinal);
        foreach (string linea in lista)
        {
            if (linea.StartsWith("JMP ", StringComparison.Ordinal) || linea.StartsWith("JPC ", StringComparison.Ordinal))
                usadas.Add(linea[4..].Trim());
        }

        return lista
            .Where(linea => !linea.StartsWith("LAB ", StringComparison.Ordinal) ||
                            usadas.Contains(linea[4..].TrimEnd(':')))
            .ToList();
    }

    // -------------------------------------------------------------------
    // Helpers de simplificación, plegado y formateo
    // -------------------------------------------------------------------
    private static Cuadruplo AplicarCopias(Cuadruplo q, Dictionary<string, string> copias)
    {
        if (q.Op is "label" or "goto" or "clear" or "error" or "read")
            return q;

        string arg1 = ControlFlowAnalyzer.EsSimbolo(q.Arg1) && copias.TryGetValue(q.Arg1, out string? c1) ? c1 : q.Arg1;
        string arg2 = ControlFlowAnalyzer.EsSimbolo(q.Arg2) && copias.TryGetValue(q.Arg2, out string? c2) ? c2 : q.Arg2;

        return arg1 == q.Arg1 && arg2 == q.Arg2 ? q : q with { Arg1 = arg1, Arg2 = arg2 };
    }

    private static Cuadruplo SimplificarExpresion(Cuadruplo q)
    {
        if (!EsOperacionPura(q.Op) || q.Op == "=")
            return q;

        // Operaciones unarias
        if (q.Arg2 == "" && q.Resultado != "_")
        {
            if (q.Op == "!" && TryBool(q.Arg1, out bool b))
                return new Cuadruplo("=", b ? "false" : "true", "", q.Resultado);
            if (q.Op == "-" && TryNumero(q.Arg1, out double val))
                return new Cuadruplo("=", FormatearNumero(-val), "", q.Resultado);
            if (q.Op == "+" && ControlFlowAnalyzer.EsSimbolo(q.Arg1))
                return new Cuadruplo("=", q.Arg1, "", q.Resultado);
            return q;
        }

        // Plegado de constantes numéricas
        if (TryNumero(q.Arg1, out double a) && TryNumero(q.Arg2, out double bNum))
        {
            switch (q.Op)
            {
                case "+": return new Cuadruplo("=", FormatearNumero(a + bNum), "", q.Resultado);
                case "-": return new Cuadruplo("=", FormatearNumero(a - bNum), "", q.Resultado);
                case "*": return new Cuadruplo("=", FormatearNumero(a * bNum), "", q.Resultado);
                case "/" when bNum != 0: return new Cuadruplo("=", FormatearNumero(a / bNum), "", q.Resultado);
                case "%" when bNum != 0: return new Cuadruplo("=", FormatearNumero(a % bNum), "", q.Resultado);
                case "^": return new Cuadruplo("=", FormatearNumero(Math.Pow(a, bNum)), "", q.Resultado);
                case "<": return new Cuadruplo("=", a < bNum ? "true" : "false", "", q.Resultado);
                case ">": return new Cuadruplo("=", a > bNum ? "true" : "false", "", q.Resultado);
                case "<=": return new Cuadruplo("=", a <= bNum ? "true" : "false", "", q.Resultado);
                case ">=": return new Cuadruplo("=", a >= bNum ? "true" : "false", "", q.Resultado);
                case "==": return new Cuadruplo("=", Math.Abs(a - bNum) < 1e-12 ? "true" : "false", "", q.Resultado);
                case "!=": return new Cuadruplo("=", Math.Abs(a - bNum) >= 1e-12 ? "true" : "false", "", q.Resultado);
            }
        }

        // Plegado de constantes booleanas
        if (TryBool(q.Arg1, out bool ba) && TryBool(q.Arg2, out bool bb))
        {
            switch (q.Op)
            {
                case "&&": return new Cuadruplo("=", (ba && bb) ? "true" : "false", "", q.Resultado);
                case "||": return new Cuadruplo("=", (ba || bb) ? "true" : "false", "", q.Resultado);
                case "==": return new Cuadruplo("=", (ba == bb) ? "true" : "false", "", q.Resultado);
                case "!=": return new Cuadruplo("=", (ba != bb) ? "true" : "false", "", q.Resultado);
            }
        }

        // Reglas algebraicas
        return q.Op switch
        {
            "+" when EsCero(q.Arg2) => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "+" when EsCero(q.Arg1) => new Cuadruplo("=", q.Arg2, "", q.Resultado),
            "-" when EsCero(q.Arg2) => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "-" when string.Equals(q.Arg1, q.Arg2, StringComparison.Ordinal) => new Cuadruplo("=", "0", "", q.Resultado),
            "*" when EsUno(q.Arg2) => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "*" when EsUno(q.Arg1) => new Cuadruplo("=", q.Arg2, "", q.Resultado),
            "*" when EsCero(q.Arg2) || EsCero(q.Arg1) => new Cuadruplo("=", "0", "", q.Resultado),
            "/" when EsUno(q.Arg2) => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "^" when EsUno(q.Arg2) => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "^" when EsCero(q.Arg2) => new Cuadruplo("=", "1", "", q.Resultado),
            "&&" when q.Arg2 == "true" => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "&&" when q.Arg1 == "true" => new Cuadruplo("=", q.Arg2, "", q.Resultado),
            "&&" when q.Arg2 == "false" || q.Arg1 == "false" => new Cuadruplo("=", "false", "", q.Resultado),
            "||" when q.Arg2 == "false" => new Cuadruplo("=", q.Arg1, "", q.Resultado),
            "||" when q.Arg1 == "false" => new Cuadruplo("=", q.Arg2, "", q.Resultado),
            "||" when q.Arg2 == "true" || q.Arg1 == "true" => new Cuadruplo("=", "true", "", q.Resultado),
            _ => q
        };
    }

    private static Cuadruplo? ReducirPotencia(Cuadruplo q)
    {
        if (q.Op == "*" && q.Arg2 == "2")
            return new Cuadruplo("+", q.Arg1, q.Arg1, q.Resultado);
        if (q.Op == "*" && q.Arg1 == "2")
            return new Cuadruplo("+", q.Arg2, q.Arg2, q.Resultado);
        if (q.Op == "^" && q.Arg2 == "2")
            return new Cuadruplo("*", q.Arg1, q.Arg1, q.Resultado);
        return null;
    }

    private static bool EsOperacionPura(string op) => op is
        "=" or "+" or "-" or "*" or "/" or "%" or "^" or
        "<" or ">" or "<=" or ">=" or "==" or "!=" or
        "&&" or "||" or "!";

    private static string ClaveExpresion(string op, string arg1, string arg2)
    {
        bool conmutativo = op is "+" or "*" or "==" or "!=" or "&&" or "||";
        if (conmutativo && string.CompareOrdinal(arg1, arg2) > 0)
            return $"{op}|{arg2}|{arg1}";
        return $"{op}|{arg1}|{arg2}";
    }

    private static void InvalidarSimbolo(
        string simbolo,
        Dictionary<string, string> copias,
        Dictionary<string, string> expresiones)
    {
        copias.Remove(simbolo);
        foreach (string k in copias.Where(kv => string.Equals(kv.Value, simbolo, StringComparison.Ordinal)).Select(kv => kv.Key).ToList())
            copias.Remove(k);

        foreach (string k in expresiones.Where(kv =>
        {
            string[] partes = kv.Key.Split('|');
            return partes.Length == 3 &&
                   (string.Equals(partes[1], simbolo, StringComparison.Ordinal) ||
                    string.Equals(partes[2], simbolo, StringComparison.Ordinal) ||
                    string.Equals(kv.Value, simbolo, StringComparison.Ordinal));
        }).Select(kv => kv.Key).ToList())
        {
            expresiones.Remove(k);
        }
    }

    private static Dictionary<string, int> ContarLecturas(IReadOnlyList<Cuadruplo> cuadruplos)
    {
        var conteo = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (Cuadruplo q in cuadruplos)
        {
            foreach (string lectura in ControlFlowAnalyzer.ObtenerLecturas(q))
                conteo[lectura] = conteo.GetValueOrDefault(lectura) + 1;
        }
        return conteo;
    }

    private static bool EsLiteral(string? s) => TryNumero(s, out _) || TryBool(s, out _);

    private static bool EsCero(string? s) => TryNumero(s, out double v) && Math.Abs(v) < 1e-12;

    private static bool EsUno(string? s) => TryNumero(s, out double v) && Math.Abs(v - 1.0) < 1e-12;

    private static bool TryNumero(string? s, out double valor) =>
        double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out valor);

    private static bool TryBool(string? s, out bool valor)
    {
        if (s == "true") { valor = true; return true; }
        if (s == "false") { valor = false; return true; }
        valor = false;
        return false;
    }

    private static string FormatearNumero(double valor)
    {
        if (Math.Abs(valor - Math.Truncate(valor)) < 1e-12 && valor is >= long.MinValue and <= long.MaxValue)
            return ((long)Math.Truncate(valor)).ToString(CultureInfo.InvariantCulture);
        return valor.ToString(CultureInfo.InvariantCulture);
    }

    private static void Registrar(
        List<OptimizationAction> pasos,
        OptimizationType tipo,
        string regla,
        string descripcion,
        int indice,
        Cuadruplo antes,
        Cuadruplo despues) =>
        Registrar(pasos, tipo, regla, descripcion, indice, Formatear(antes), Formatear(despues));

    private static void Registrar(
        List<OptimizationAction> pasos,
        OptimizationType tipo,
        string regla,
        string descripcion,
        int indice,
        string antes,
        string despues)
    {
        pasos.Add(new OptimizationAction(tipo, regla, descripcion, indice, antes, despues));
    }

    public static string Formatear(Cuadruplo q) =>
        CuadruplosGenerator.Codigo3D([q]);
}
