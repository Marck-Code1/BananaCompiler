# Fase de Optimización — BananaCompiler

Este documento describe **por qué** se eligieron los métodos implementados en la fase de optimización de **BananaCompiler** y **cómo** están construidos (archivos, clases, funciones y visualización en ventana), cubriendo los temas **3.1** y **3.2** tomando como referencia el Capítulo 9 de *Teoría de Autómatas. Un enfoque práctico* y corrigiendo/modernizando sus puntos incompletos con técnicas estándar de compiladores.

---

## 0. ¿Qué hace este programa? (Explicación básica y didáctica)

Imagina que escribes una receta de cocina en un lenguaje sencillo llamado **Banana** (con instrucciones como `start`, `read`, `write`, `if`, `while`, `end`). **BananaCompiler** es una aplicación visual (de escritorio en Windows) que **lee tu programa paso a paso como lo hace un compilador real** y te muestra todo lo que ocurre por dentro, sin llegar a ejecutar el programa como un archivo `.exe`.

En términos muy simples, cuando escribes o cargas un programa en la ventana, BananaCompiler hace **cuatro cosas principales**:

1. **Separa el texto en piezas (*Análisis Léxico*):** lee letra por letra y agrupa palabras clave (`if`, `while`), nombres de variables (`x`, `total`), números (`15`) y símbolos (`+`, `=`). Si escribes un carácter inválido o una cadena sin cerrar, te avisa dónde está el error.
2. **Revisa la gramática y el sentido (*Análisis Sintáctico y Semántico*):** comprueba que las piezas estén en el orden correcto (por ejemplo, que cada `if` tenga su `then` y su `endif`) y que las operaciones tengan sentido (por ejemplo, que los tipos de datos coincidan). Con esto arma un **árbol sintáctico** y una **tabla de símbolos** (la lista de variables).
3. **Traduce el programa a pasos simples (*Código Intermedio*):** convierte tu código Banana en instrucciones muy pequeñas y ordenadas (una operación por línea), usando formatos estándar de compiladores: **Notaciones**, **Cuádruplos**, **Código de 3 Direcciones (3D)** y **Código P**. Por ejemplo, `z = 15 + 15 * 2` se descompone en multiplicar primero `15 * 2` y luego sumarlo a `15`.
4. **Limpia y mejora esas instrucciones (*Optimización y Costos*):** toma el código intermedio y lo hace más corto y rápido **sin cambiar el resultado final del programa**. Por ejemplo:
   - Si ve `15 + 15 * 2 - 10`, lo calcula de una vez y deja `35` (*plegado de constantes*).
   - Si ve `x + 0` o `z * 1`, lo simplifica a `x` o `z` (*reducción algebraica*).
   - Si un cálculo dentro de un ciclo (`while`) nunca cambia, lo saca fuera del ciclo para no repetirlo en cada vuelta (*LICM*).
   - Si una condición siempre es falsa (como `if 2 > 5`), elimina esa rama porque nunca se va a ejecutar (*código inalcanzable*).
   - Al final, te muestra en la pestaña **"Optimización y Costos"** el código ya optimizado, la lista exacta de mejoras aplicadas, una tabla comparativa de **costos antes vs. después** (instrucciones, memoria, pila y tiempo estimado) y los **bloques de flujo de datos** del programa.

---

## 1. Criterios generales y por qué se eligieron estos métodos (3.2.2)

En el libro de referencia, algunos ejemplos de optimización son incompletos o conceptualmente desactualizados (por ejemplo, presentar la "optimización global" como eliminación de espacios en blanco o sangrías del código fuente, cuando el compilador trabaja sobre representación intermedia). Por ello, en **BananaCompiler** la optimización opera directamente sobre la **Representación Intermedia (Cuádruplos, Código 3D y Código P)** respetando tres criterios fundamentales:

1. **Preservación estricta de la semántica observable:** ninguna transformación elimina instrucciones con efectos observables (`write`, `read`, `rand`, `move`, `clear`) ni altera el valor final de variables de usuario salvo cuando son reescritas antes de leerse.
2. **Composición en pasadas iterativas hasta punto fijo:** `CuadruplosOptimizer.Optimizar` ejecuta hasta 4 rondas (`Local -> Ciclos -> Global -> Mirilla`) y se detiene en cuanto una ronda no produce nuevas transformaciones. Esto permite que, por ejemplo, un *plegado de constantes* local habilite la *eliminación de un salto condicional* global y luego la *eliminación de código inalcanzable*.
3. **Separación por niveles de alcance:** cada tipo de optimización actúa en el nivel donde es seguro y eficiente (bloque básico, ciclo natural, grafo de flujo completo o ventana deslizante).

---

## 2. Cómo se implementó cada tema (archivos, clases y funciones)

Todos los componentes de optimización viven en la carpeta `Optimizer/`:

- `Optimizer/OptimizationModels.cs`: define `OptimizationType`, `OptimizationAction`, `BasicBlock`, `ExecutionCost` y `OptimizationResult`.
- `Optimizer/ControlFlowAnalyzer.cs`: construye bloques básicos, CFG, detección de ciclos y análisis iterativo de variables vivas.
- `Optimizer/CostAnalyzer.cs`: calcula las métricas de costo de ejecución (memoria, registros, pilas y tiempo).
- `Optimizer/CuadruplosOptimizer.cs`: orquesta las 4 fases de optimización sobre cuádruplos y la pasada de mirilla sobre Código P.

### 3.1.1 Optimizaciones Locales (`CuadruplosOptimizer.OptimizarLocal`)

- **Por qué:** dentro de un mismo bloque básico (secuencia lineal sin saltos ni etiquetas intermedias) el flujo es determinista, lo que permite optimizar expresiones sin riesgo de saltos externos.
- **Cómo:**
  - `AplicarCopias`: propagación de copias local (`T1 = x` sustituye usos posteriores de `T1` hasta que `T1` o `x` cambien).
  - `SimplificarExpresion`:
    - *Plegado de constantes*: evalúa en tiempo de compilación operaciones aritméticas (`+`, `-`, `*`, `/`, `%`, `^`), relacionales (`<`, `>`, `<=`, `>=`, `==`, `!=`) y lógicas (`&&`, `||`, `!`) sobre literales (protegiendo división/módulo entre cero).
    - *Reducción algebraica*: aplica identidades (`x + 0 -> x`, `x * 1 -> x`, `x * 0 -> 0`, `x / 1 -> x`, `x ^ 0 -> 1`, `x ^ 1 -> x`, `x - x -> 0`, `x && true -> x`, `x || false -> x`, etc.).
  - *Subexpresiones comunes locales (CSE)*: usa `ClaveExpresion` (normalizando operadores conmutativos `+`, `*`, `==`, `!=`, `&&`, `||`) para reutilizar temporales ya calculados en el mismo bloque mientras sus operandos no hayan sido modificados (`InvalidarSimbolo`).

### 3.1.2 Optimizaciones de Ciclos (`CuadruplosOptimizer.OptimizarCiclos`)

- **Por qué:** el código dentro de ciclos se ejecuta múltiples veces; reducir el costo de una instrucción o sacarla fuera del ciclo multiplica el ahorro en tiempo de ejecución.
- **Cómo:**
  - **Reducción de potencia (`ReducirPotencia`):** en bloques con `ProfundidadCiclo > 0`, sustituye multiplicaciones por `2` (`x * 2` o `2 * x`) por sumas (`x + x`) y potencias al cuadrado (`x ^ 2`) por multiplicaciones (`x * x`), que tienen menor costo máquina.
  - **Movimiento de código invariante de ciclo (LICM):** detecta aristas de retroceso (`v <= u` en `ControlFlowAnalyzer`), identifica los símbolos modificados dentro del ciclo (`escritasEnCiclo`) y extrae temporales puros de definición única cuyos operandos no cambian en el ciclo, colocándolos en el *pre-header* justo antes de la etiqueta de entrada del ciclo.

### 3.1.3 Optimizaciones Globales (`CuadruplosOptimizer.OptimizarGlobal`)

- **Por qué:** en lugar de manipular espacios o sangrías del código fuente, la optimización global real analiza todo el **Grafo de Flujo de Control (CFG)** para eliminar ramas imposibles y cómputo sin efecto.
- **Cómo:**
  - **Plegado de saltos constantes:** convierte `ifFalse true goto L` en nada (eliminado), `ifFalse false goto L` en `goto L` (y análogo para `ifTrue`).
  - **Eliminación de código inalcanzable:** realiza recorrido BFS desde el bloque `B0` siguiendo `Sucesores` en el CFG y descarta los bloques no alcanzables.
  - **Propagación global de constantes de definición única:** si un símbolo tiene exactamente una escritura en todo el programa y es un literal, propaga ese valor constante a todas sus lecturas.
  - **Eliminación de código muerto global (DCE):** recorre cada bloque de atrás hacia adelante usando los conjuntos `OUT` de variables vivas calculados por `ControlFlowAnalyzer`; elimina operaciones puras cuyo resultado no está vivo después de la instrucción.

### 3.1.4 Optimización de Mirilla (`CuadruplosOptimizer.OptimizarMirilla` y `OptimizarCodigoP`)

- **Por qué:** después de las pasadas globales y de ciclos suelen quedar secuencias cortas redundantes (temporales puente de un solo uso o saltos contiguos) fáciles de limpiar con una ventana deslizante.
- **Cómo:**
  - **Fusión de temporal de un solo uso:** `T1 = a + b; x = T1` se fusiona en `x = a + b` cuando `T1` solo se lee una vez (`ContarLecturas`).
  - **Autoasignaciones:** elimina `x = x`.
  - **Saltos a etiqueta contigua:** elimina `goto L1` si la instrucción inmediata siguiente es `label L1`.
  - **Encadenamiento de saltos:** si `L1:` va seguido de `goto L2`, redirige los saltos hacia `L1` directamente a `L2`.
  - **Etiquetas huérfanas:** elimina `label L` si ningún salto la referencia.
  - **Código P:** `OptimizarCodigoP` elimina `JMP L` seguido de `LAB L:` y etiquetas `LAB` sin referencias.

### 3.2.1 Costos de Ejecución (`CostAnalyzer.Calcular`)

Calcula y compara métricas antes (`CostoOriginal`) y después (`CostoOptimizado`):

- **Memoria:** conteo de instrucciones (`Instrucciones`), `Temporales` distintos, `Variables` distintas, `AccesosMemoria` (lecturas/escrituras de símbolos no constantes) y `BytesMemoriaEstimados` (`(Variables + Temporales + Instrucciones) * 4`).
- **Registros (`PresionRegistros`):** máximo número de símbolos simultáneamente vivos en cualquier punto de cualquier bloque básico, calculado recorriendo los bloques hacia atrás con los conjuntos `OUT`.
- **Pilas (`ProfundidadPila`):** simulación de altura máxima de pila sobre el Código P (`LOD/LDC/LDB/LDS` suman `+1`, operadores binarios `-1`, `STO/OUT/JPC/RND` `-1`, `MOV` `-2`).
- **Tiempo ponderado (`CostoTiempo`):** suma por instrucción del peso de operación (`label = 0`; `=`, suma/resta/relacionales/lógicos = `1`; saltos = `2`; `*`, `/`, `%` = `3`; E/S y gráficos = `4`; `^` = `5`) multiplicado por `10^ProfundidadCiclo`.

### 3.2.3 Herramienta de Análisis de Flujo de Datos (`ControlFlowAnalyzer.Analizar`)

Implementa el **Grafo de Flujo de Control (CFG)** y **Análisis Iterativo de Flujo de Datos**:

1. Identifica líderes (inicio de programa, `label`, instrucción posterior a `goto`/`ifFalse`/`ifTrue`) para particionar en `BasicBlock`.
2. Construye `Sucesores` y `Predecesores`.
3. Detecta ciclos naturales mediante aristas de retroceso (`v <= u`) y calcula `ProfundidadCiclo`.
4. Resuelve iterativamente hasta punto fijo las ecuaciones de **Variables Vivas** hacia atrás:
   - `OUT[B] = ⋃_{S ∈ Sucesores(B)} IN[S]`
   - `IN[B] = USE[B] ∪ (OUT[B] - DEF[B])`

---

## 3. Extra: Cómo se implementó la visualización en ventana

Para seguir el mismo patrón de las fases previas del compilador (que muestran árbol, notaciones, cuádruplos, código P y pila semántica dentro de `tabControl1` en `Form1`), se integró la fase de optimización en la ventana principal sin acoplar la lógica de compilación con la interfaz gráfica:

1. **Contenedor principal (`Form1.Designer.cs`):** se agregó `tabPage5` con el título `"Optimización y Costos"` dentro de `tabControl1`.
2. **Construcción modular de la vista (`Form1.Optimization.cs`):** mediante una clase parcial `partial class Form1`, el método `InitializeOptimizationView()` crea dinámicamente un `TabControl` (`tabOptimizacion`) con cuatro subpestañas:
   - **Código Optimizado:** un `SplitContainer` con `dgCuadruplosOpt` (`DataGridView` de 5 columnas: `#`, `Op`, `Arg1`, `Arg2`, `Resultado`) en la parte superior y un `TabControl` inferior con `rtbCodigo3DOpt` y `rtbCodigoPOpt`.
   - **Transformaciones (3.1):** `dgOptimizaciones` (`DataGridView`) que lista cada optimización aplicada con su `Tipo` (`Local`, `Ciclos`, `Global`, `Mirilla`), `Regla`, `Antes`, `Después` y `Descripción`.
   - **Costos (3.2.1 - 3.2.2):** un `SplitContainer` con `dgCostos` (tabla comparativa `Métrica | Original | Optimizado | Mejora %`) y `rtbCriteriosOpt` (resumen cuantitativo y criterios aplicados).
   - **Flujo de Datos / CFG (3.2.3):** `dgFlujoDatos` que muestra cada bloque básico (`B0`, `B1`, ...), rango de instrucciones, profundidad de ciclo, `Pred`, `Succ`, `USE`, `DEF`, `IN` y `OUT`.
3. **Ciclo de actualización en tiempo real (`Form1.cs`):**
   - El constructor llama a `InitializeOptimizationView()`.
   - `clearAll()` invoca `clearOptimization()` antes de cada análisis.
   - `analyzeSyntax(...)` invoca `updateOptimizacion(result.SyntaxTree, out optInfo)` inmediatamente después de generar cuádruplos y código P, y agrega el resumen de mejora en `txtReporte`.
