using BananaCompiler.Lexer;
using BananaCompiler.Models;
using BananaCompiler.Parser;
using ScintillaNET;
using System.Diagnostics;

namespace BananaCompiler
{
    public partial class Form1 : Form
    {
        private TransitionTable transitionTable = null!;
        private readonly System.Windows.Forms.Timer analysisDebounceTimer;
        internal Dictionary<string, Identifier> Identifiers = [];
        private List<Token> lexicalTokens = [];

        public Form1()
        {
            InitializeComponent();

            analysisDebounceTimer = new System.Windows.Forms.Timer
            {
                Interval = 400,
            };
            components ??= new System.ComponentModel.Container();
            components.Add(analysisDebounceTimer);
            analysisDebounceTimer.Tick += analysisDebounceTimer_Tick;

            txtCode.Margins[0].Width = 16;
            txtTokens.Margins[0].Width = 16;
            txtCode.TabWidth = 2;
            txtTokens.TabWidth = 2;
            lblErroresSintacticos.Text = "Errores Sintácticos y Semánticos";
            dgSimbolos.AllowUserToAddRows = false;
            dgErrores.AllowUserToAddRows = false;
            dgErroresSintacticos.AllowUserToAddRows = false;
            dgCuadruplos.AllowUserToAddRows = false;
            InitializeOptimizationView();
            InitializeObjectCodeView();
            InitializeResponsiveLayout();
        }

        private void Form1_Load(object sender, EventArgs e)
        {
            transitionTable = SqliteTransitionTableSource.Load("data.db");
        }

        private void handleToken(string token)
        {
            txtTokens.AddText(token + ' ');
        }

        private void handleIdToken(string token, string lexeme)
        {
            if (!Identifiers.TryGetValue(lexeme, out Identifier? value))
            {
                var identificador = new Identifier()
                {
                    Id = Identifiers.Count + 1,
                    Name = lexeme
                };
                value = identificador;
                Identifiers[lexeme] = value;
                dgSimbolos.Rows.Add(identificador.Id, lexeme);
            }
            txtTokens.AddText(token + value.Id + ' ');
        }

        private void updateSimbolos(IReadOnlyList<SymbolAssignment> symbols)
        {
            dgSimbolos.Rows.Clear();
            var displayedNames = new HashSet<string>(StringComparer.Ordinal);
            foreach (SymbolAssignment symbol in symbols.OrderBy(symbol => symbol.Address))
            {
                if (!Identifiers.TryGetValue(symbol.Name, out Identifier? identifier))
                    continue;

                dgSimbolos.Rows.Add(identifier.Id, symbol.Name, symbol.DataType, symbol.Value,
                    symbol.Scope, symbol.AddressHex, symbol.Size);
                displayedNames.Add(symbol.Name);
            }

            // Conserva los identificadores léxicos no declarados o pendientes por errores.
            foreach (Identifier identifier in Identifiers.Values.OrderBy(identifier => identifier.Id))
            {
                if (!displayedNames.Contains(identifier.Name))
                    dgSimbolos.Rows.Add(identifier.Id, identifier.Name);
            }
        }

        private void handleErrorToken(int line, int column, string data)
        {
            dgErrores.Rows.Add($"{line}:{column}", data);
            btnGuardarArchivo.Enabled = false;
        }

        private void onToken(Token token)
        {
            switch (token.Kind)
            {
                case TokenKinds.Identifier:
                    lexicalTokens.Add(token);
                    handleIdToken(token.Kind, token.Lexeme);
                    break;
                case TokenKinds.Error:
                    handleErrorToken(token.Line, token.Column, token.Lexeme);
                    handleToken(token.Kind);
                    break;
                case TokenKinds.EndOfFile:
                    lexicalTokens.Add(token);
                    break;
                default:
                    lexicalTokens.Add(token);
                    handleToken(token.Kind);
                    break;
            }
        }

        private int maxLineNumberCharLength;

        private void txtCode_TextChanged_Lines(object sender, EventArgs e)
        {
            var maxLineNumberCharLength = txtCode.Lines.Count.ToString().Length;
            if (maxLineNumberCharLength == this.maxLineNumberCharLength)
                return;
            const int padding = 2;
            txtCode.Margins[0].Width = txtCode.TextWidth(Style.LineNumber, new string('9', maxLineNumberCharLength + 1)) + padding;
            this.maxLineNumberCharLength = maxLineNumberCharLength;
        }

        private void txtTokens_TextChanged_Lines(object sender, EventArgs e)
        {
            var maxLineNumberCharLength = txtTokens.Lines.Count.ToString().Length;
            if (maxLineNumberCharLength == this.maxLineNumberCharLength)
                return;
            const int padding = 2;
            txtTokens.Margins[0].Width = txtTokens.TextWidth(Style.LineNumber, new string('9', maxLineNumberCharLength + 1)) + padding;
            this.maxLineNumberCharLength = maxLineNumberCharLength;
        }

        private void highlightErrors(Scintilla scintilla)
        {
            string text = scintilla.Text;
            scintilla.LexerName = null;
            scintilla.Styles[1].ForeColor = Color.Red;
            int index = 0;
            while ((index = text.IndexOf(TokenKinds.Error, index)) != -1)
            {
                scintilla.StartStyling(index);
                scintilla.SetStyling(TokenKinds.Error.Length, 1);

                index += TokenKinds.Error.Length;
            }
        }

        private void clearAll()
        {
            Identifiers = [];
            lexicalTokens = [];
            txtTokens.Text = "";
            btnGuardarArchivo.Enabled = true;
            dgSimbolos.Rows.Clear();
            dgErrores.Rows.Clear();
            dgErroresSintacticos.Rows.Clear();
            tvArbolSintactico.Nodes.Clear();
            rtbNotacionPrefija.Text = "";
            txtInfija.Text = "";
            rtbNotacionPostfija.Text = "";
            dgCuadruplos.Rows.Clear();
            rtbCodigo3D.Text = "";
            txtCodigoP.Text = "";
            rtbPilaSemantica.Text = "";
            clearOptimization();
            clearObjectCode();
        }

        private void txtCode_TextChanged(object sender, EventArgs e)
        {
            analysisDebounceTimer.Stop();
            analysisDebounceTimer.Start();
        }

        private void analysisDebounceTimer_Tick(object? sender, EventArgs e)
        {
            analysisDebounceTimer.Stop();
            ProcesarCodigoFuente();
        }

        private void ProcesarCodigoFuente()
        {
            var sw = Stopwatch.StartNew();
            clearAll();

            var lexer = new LexicalAnalyzer(transitionTable);
            var tokens = lexer.Tokenize(txtCode.Text, includeEndOfFile: true);
            var tokenIndex = 0;

            for (int i = 0; i < txtCode.Lines.Count; i++)
            {
                var lineNumber = i + 1;
                while (tokenIndex < tokens.Count && tokens[tokenIndex].Line == lineNumber)
                {
                    onToken(tokens[tokenIndex]);
                    tokenIndex++;
                }

                if (i != txtCode.Lines.Count - 1)
                    txtTokens.AddText(Environment.NewLine);
            }

            highlightErrors(txtTokens);

            var lexicalErrorCount = countRows(dgErrores);
            var syntaxErrorCount = 0;
            string treeInfo = "Árbol: (sin analizador sintáctico)";
            string pileInfo = "Pila semántica: (sin datos)";
            string optInfo = "Optimización: (sin datos)";
            if (lexicalErrorCount == 0)
            {
                syntaxErrorCount = analyzeSyntax(out treeInfo, out pileInfo, out optInfo);
            }

            txtReporte.Text = @$"Líneas de código: {txtTokens.Lines.Count}
Cantidad Símbolos: {countRows(dgSimbolos)}
Errores Léxicos: {lexicalErrorCount}
Errores Sintácticos y Semánticos: {syntaxErrorCount}
{treeInfo} | {pileInfo} | {optInfo}";
            var elapsed = sw.Elapsed.TotalMilliseconds;
            Debug.WriteLine(elapsed.ToString());
        }

        private int analyzeSyntax(out string treeInfo, out string pileInfo, out string optInfo)
        {
            var parser = new TopDownParser(lexicalTokens);
            var result = parser.Parse();
            updateSimbolos(result.ScopedSymbols);
            updateArbolYNotaciones(result.SyntaxTree);
            updateCuadruplos(result.SyntaxTree);
            updateCodigoP(result.SyntaxTree);
            updatePilaSemantica(result);
            updateOptimizacion(result.SyntaxTree, out optInfo);
            bool hasSyntaxOrSemanticErrors = result.Errors.Count + result.SemanticErrors.Count > 0;
            updateObjectCode(result.SyntaxTree, result.ScopedSymbols, hasSyntaxOrSemanticErrors);

            foreach (Diagnostic diagnostic in result.Diagnostics)
            {
                dgErroresSintacticos.Rows.Add($"{diagnostic.Token.Line}:{diagnostic.Token.Column}",
                    diagnostic.Format());
            }

            treeInfo = result.SyntaxTree is null
                ? "Árbol: no construido"
                : $"Árbol: raíz {result.SyntaxTree.Kind} ({CountNodes(result.SyntaxTree)} nodos)";
            pileInfo = $"Pila semántica: {result.SemanticPileLog.Count} reducciones";

            return result.Errors.Count + result.SemanticErrors.Count;
        }

        private static int CountNodes(SyntaxNode node)
        {
            int count = 1;
            foreach (SyntaxNode child in node.Children)
                count += CountNodes(child);
            return count;
        }

        private void updateArbolYNotaciones(SyntaxNode? root)
        {
            // Árbol visual y notaciones se actualizan juntos con cada análisis.
            rtbNotacionPrefija.Text = NotacionesGenerator.Prefija(root);
            txtInfija.Text = NotacionesGenerator.Infija(root);
            rtbNotacionPostfija.Text = NotacionesGenerator.Postfija(root);

            tvArbolSintactico.BeginUpdate();
            tvArbolSintactico.Nodes.Clear();
            TreeNode? treeRoot = AstTreeViewBuilder.Build(root);
            if (treeRoot is not null)
            {
                tvArbolSintactico.Nodes.Add(treeRoot);
                treeRoot.Expand();
                if (treeRoot.Nodes.Count > 0)
                    treeRoot.Nodes[0].Expand();
            }
            tvArbolSintactico.EndUpdate();
        }

        private void updateCuadruplos(SyntaxNode? root)
        {
            // Cuádruplos y código 3D se derivan del mismo AST validado.
            IReadOnlyList<Cuadruplo> cuadruplos = CuadruplosGenerator.Generar(root);
            dgCuadruplos.Rows.Clear();
            int numero = 0;
            foreach (Cuadruplo quad in cuadruplos)
                dgCuadruplos.Rows.Add(++numero, quad.Op, quad.Arg1, quad.Arg2, quad.Resultado);
            rtbCodigo3D.Text = CuadruplosGenerator.Codigo3D(cuadruplos);
        }

        private void updateCodigoP(SyntaxNode? root)
        {
            txtCodigoP.Text = root is null
                ? string.Empty
                : string.Join(Environment.NewLine, PCodeGenerator.Generar(root));
        }

        private void updatePilaSemantica(ParseResult result)
        {
            // Traza de reducciones que SemanticPile registró durante el análisis:
            // cada registro llega como "L{linea}: {reducción con precedencia}".
            rtbPilaSemantica.Text = string.Join(Environment.NewLine, result.SemanticPileLog);
        }

        private static int countRows(DataGridView grid)
        {
            return grid.Rows.Cast<DataGridViewRow>().Count(row => !row.IsNewRow);
        }

        private static string? ObtenerCarpetaSamples()
        {
            string[] candidatos =
            [
                Path.Combine(AppContext.BaseDirectory, "Samples"),
                Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..", "..", "Samples")),
                Path.Combine(Environment.CurrentDirectory, "Samples")
            ];

            return candidatos.FirstOrDefault(Directory.Exists);
        }

        private string? loadTextFromFile()
        {
            using var openFileDialog = new OpenFileDialog();
            openFileDialog.Filter = "Banana files (*.banana)|*.banana|Text files (*.txt)|*.txt|All files (*.*)|*.*";
            openFileDialog.Title = "Open a Banana File";
            openFileDialog.RestoreDirectory = true;
            if (ObtenerCarpetaSamples() is string samplesDir)
                openFileDialog.InitialDirectory = samplesDir;

            if (openFileDialog.ShowDialog() == DialogResult.OK)
            {
                txtNombreApp.Text = Path.GetFileNameWithoutExtension(openFileDialog.FileName);
                return File.ReadAllText(openFileDialog.FileName);
            }

            return null;
        }

        private void saveTextToFile(string title, string content)
        {
            using var saveFileDialog = new SaveFileDialog();
            saveFileDialog.Filter = "Text files (*.txt)|*.txt|All files (*.*)|*.*";
            saveFileDialog.Title = title;
            saveFileDialog.DefaultExt = "txt";
            saveFileDialog.AddExtension = true;
            if (saveFileDialog.ShowDialog() == DialogResult.OK)
            {
                File.WriteAllText(saveFileDialog.FileName, content);
            }
        }

        private void btnCargar_Click(object sender, EventArgs e)
        {
            var content = loadTextFromFile();
            if (content != null)
            {
                txtCode.Text = content;
            }
        }

        private void btnGuardarPrograma_Click(object sender, EventArgs e)
        {
            saveTextToFile("Guardar programa", txtCode.Text);
        }

        private void btnGuardarArchivo_Click(object sender, EventArgs e)
        {
            saveTextToFile("Guardar archivo de tokens", txtTokens.Text);
        }

        private void lblLenguaje_Click(object sender, EventArgs e)
        {

        }

        private void tvArbolSintactico_AfterSelect(object sender, TreeViewEventArgs e)
        {

        }
    }
}
