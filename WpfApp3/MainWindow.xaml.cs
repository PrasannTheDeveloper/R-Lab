using System;
using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Documents;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Navigation;
using System.Windows.Shapes;
using System.Data.SQLite;
using System.Linq;
using Microsoft.Win32;
using System.Net.Http;
using System.Text.RegularExpressions;

namespace WpfApp3
{
    public partial class MainWindow : Window, INotifyPropertyChanged
    {
        private string rExecutablePath = @"C:\Program Files\R\R-4.5.1\bin\Rscript.exe";
        private string tempScriptPath;
        private string backgroundImagePath;
        private string settingsFilePath;
        private string databasePath;
        private TabItem activeTab;
        private int newTabCounter = 1;
        private SQLiteConnection dbConnection;
        public ObservableCollection<TabItem> CodeTabs { get; set; }
        public event PropertyChangedEventHandler PropertyChanged;
        public string BackgroundImagePath
        {
            get => backgroundImagePath;
            set
            {
                backgroundImagePath = value;
                OnPropertyChanged(nameof(BackgroundImagePath));
                UpdateBackground();
                SaveSettings();
            }
        }

        public ICommand RunCommand { get; private set; }
        public ICommand SaveCommand { get; private set; }
        public ICommand LoadCommand { get; private set; }
        public ICommand NewTabCommand { get; private set; }
        public ICommand CloseTabCommand { get; private set; }
        public MainWindow()
        {
            InitializeComponent();
            InitializeCommands();
            InitializeApp();
            // Set up data context for bindings
            DataContext = this;
            // Initialize tabs collection
            CodeTabs = new ObservableCollection<TabItem>();
            CodeTabsTabControl.ItemsSource = CodeTabs;
            // Setup event handlers
            SetupEventHandlers();
            // Load saved sessions and create initial tab if none exist
            LoadSavedSessions();
            if (CodeTabs.Count == 0)
            {
                AddNewTab();
            }
        }
        private void InitializeCommands()
        {
            RunCommand = new RelayCommand(async () => await ExecuteCurrentCode());
            SaveCommand = new RelayCommand(() => SaveCurrentTab());
            LoadCommand = new RelayCommand(() => LoadButton_Click(null, null));
            NewTabCommand = new RelayCommand(() => AddNewTab());
            CloseTabCommand = new RelayCommand(() => CloseCurrentTab());
        }
        private void SetupEventHandlers()
        {
            CodeEditor.TextChanged += CodeEditor_TextChanged;
            CodeEditor.SelectionChanged += CodeEditor_SelectionChanged;
            CodeEditor.KeyDown += CodeEditor_KeyDown;
            // Auto-save timer
            var autoSaveTimer = new System.Windows.Threading.DispatcherTimer();
            autoSaveTimer.Interval = TimeSpan.FromSeconds(30);
            autoSaveTimer.Tick += (s, e) => SaveCurrentSessionToDatabase();
            autoSaveTimer.Start();
        }
        private void InitializeApp()
        {
            // Create temp directory for R scripts
            string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RCodeRunner");
            if (!Directory.Exists(tempDir))
                Directory.CreateDirectory(tempDir);
            tempScriptPath = System.IO.Path.Combine(tempDir, "temp_script.R");
            // Set up settings file path
            string appDataPath = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
            string settingsDir = System.IO.Path.Combine(appDataPath, "RCodeRunner");
            if (!Directory.Exists(settingsDir))
                Directory.CreateDirectory(settingsDir);
            settingsFilePath = System.IO.Path.Combine(settingsDir, "settings.json");
            databasePath = System.IO.Path.Combine(settingsDir, "sessions.db");
            // Initialize database
            InitializeDatabase();
            // Load settings if exists
            LoadSettings();
            // Update status bar
            UpdateStatusBar();
            CheckRInstallation();
        }
        private void InitializeDatabase()
        {
            try
            {
                string connectionString = $"Data Source={databasePath};Version=3;";
                dbConnection = new SQLiteConnection(connectionString);
                dbConnection.Open();
                string createTableQuery = @"
                    CREATE TABLE IF NOT EXISTS Sessions (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        TabName TEXT NOT NULL,
                        Content TEXT NOT NULL,
                        FilePath TEXT,
                        IsActive INTEGER DEFAULT 0,
                        LastModified DATETIME DEFAULT CURRENT_TIMESTAMP
                    )";
                using (var command = new SQLiteCommand(createTableQuery, dbConnection))
                {
                    command.ExecuteNonQuery();
                }
            }
            catch (Exception ex)
            {
                MessageBox.Show($"Database initialization error: {ex.Message}", "Database Error", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
        private void LoadSavedSessions()
        {
            try
            {
                if (dbConnection == null) return;
                string selectQuery = "SELECT * FROM Sessions ORDER BY LastModified DESC";
                using (var command = new SQLiteCommand(selectQuery, dbConnection))
                using (var reader = command.ExecuteReader())
                {
                    while (reader.Read())
                    {
                        var tab = CreateTabFromDatabase(
                            reader["TabName"].ToString(),
                            reader["Content"].ToString(),
                            reader["FilePath"].ToString(),
                            Convert.ToBoolean(reader["IsActive"])
                        );
                        CodeTabs.Add(tab);
                    }
                }
                // Select the last active tab or the first one
                var activeTab = CodeTabs.FirstOrDefault(t => ((CodeDocument)t.Tag).IsActive);
                if (activeTab != null)
                {
                    CodeTabsTabControl.SelectedItem = activeTab;
                }
                else if (CodeTabs.Count > 0)
                {
                    CodeTabsTabControl.SelectedItem = CodeTabs[0];
                }
            }
            catch (Exception ex)
            {
                // If there's an error loading sessions, just start fresh
                Debug.WriteLine($"Error loading sessions: {ex.Message}");
            }
        }
        private TabItem CreateTabFromDatabase(string tabName, string content, string filePath, bool isActive)
        {
            var newTab = new TabItem();
            var headerPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var nameBlock = new TextBlock
            {
                Text = tabName,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontWeight = FontWeights.Medium
            };
            var closeButton = new Button
            {
                Content = "✕",
                Width = 16,
                Height = 16,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170)),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                ToolTip = "Close tab"
            };
            closeButton.MouseEnter += (s, e) =>
            {
                closeButton.Background = new SolidColorBrush(Color.FromRgb(220, 53, 69));
                closeButton.Foreground = Brushes.White;
            };
            closeButton.MouseLeave += (s, e) =>
            {
                closeButton.Background = Brushes.Transparent;
                closeButton.Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170));
            };
            closeButton.Click += (s, e) =>
            {
                e.Handled = true;
                CloseTab(newTab);
            };
            nameBlock.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    RenameTab(newTab, nameBlock);
                }
            };
            headerPanel.Children.Add(nameBlock);
            headerPanel.Children.Add(closeButton);
            newTab.Header = headerPanel;
            newTab.Tag = new CodeDocument
            {
                FilePath = filePath,
                Content = content,
                IsModified = false,
                IsActive = isActive
            };
            return newTab;
        }
        private void SaveCurrentSessionToDatabase()
        {
            try
            {
                if (dbConnection == null) return;
                string deleteQuery = "DELETE FROM Sessions";
                using (var command = new SQLiteCommand(deleteQuery, dbConnection))
                {
                    command.ExecuteNonQuery();
                }
                foreach (TabItem tab in CodeTabs)
                {
                    var tabDocument = (CodeDocument)tab.Tag;
                    var headerPanel = tab.Header as StackPanel;
                    var nameBlock = headerPanel?.Children.OfType<TextBlock>().FirstOrDefault();
                    string tabName = nameBlock?.Text?.Replace(" *", "") ?? "Untitled";
                    string insertQuery = @"
                INSERT INTO Sessions (TabName, Content, FilePath, IsActive, LastModified) 
                VALUES (@tabName, @content, @filePath, @isActive, @lastModified)";
                    using (var command = new SQLiteCommand(insertQuery, dbConnection))
                    {
                        command.Parameters.AddWithValue("@tabName", tabName);
                        command.Parameters.AddWithValue("@content", GetTabContent(tab));
                        command.Parameters.AddWithValue("@filePath", tabDocument.FilePath ?? "");
                        command.Parameters.AddWithValue("@isActive", tab == activeTab);
                        command.Parameters.AddWithValue("@lastModified", DateTime.Now);
                        command.ExecuteNonQuery();
                    }
                }
                UpdateSessionStatus("Session auto-saved");
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error saving session: {ex.Message}");
            }
        }
        private string GetTabContent(TabItem tab)
        {
            if (tab == activeTab && CodeEditor != null)
            {
                return CodeEditor.Text;
            }
            else
            {
                var document = (CodeDocument)tab.Tag;
                return document.Content;
            }
        }
        private async void CheckRInstallation()
        {
            // Check common R installation paths
            string[] commonPaths = {
                @"C:\Program Files\R\R-4.5.1\bin\Rscript.exe",
                @"C:\Program Files\R\R-4.5.0\bin\Rscript.exe",
                @"C:\Program Files\R\R-4.4.1\bin\Rscript.exe",
                @"C:\Program Files\R\R-4.3.3\bin\Rscript.exe"
            };
            bool foundR = false;
            foreach (string path in commonPaths)
            {
                if (File.Exists(path))
                {
                    rExecutablePath = path;
                    foundR = true;
                    break;
                }
            }
            // Try to find R in registry
            if (!foundR)
            {
                try
                {
                    string regPath = @"SOFTWARE\R-core\R";
                    using (RegistryKey key = Registry.LocalMachine.OpenSubKey(regPath))
                    {
                        if (key != null)
                        {
                            string installPath = key.GetValue("InstallPath")?.ToString();
                            if (!string.IsNullOrEmpty(installPath))
                            {
                                string scriptPath = System.IO.Path.Combine(installPath, "bin", "Rscript.exe");
                                if (File.Exists(scriptPath))
                                {
                                    rExecutablePath = scriptPath;
                                    foundR = true;
                                }
                            }
                        }
                    }
                }
                catch { }
            }
            if (!foundR)
            {
                await ShowRInstallationDialog();
            }
        }
        private async Task ShowRInstallationDialog()
        {
            var result = MessageBox.Show(
                "R is not found on your system.\n\n" +
                "Would you like to:\n" +
                "• YES: Download R from the official website\n" +
                "• NO: Manually specify R installation path\n" +
                "• CANCEL: Continue without R (limited functionality)",
                "R Installation Required",
                MessageBoxButton.YesNoCancel,
                MessageBoxImage.Question);
            switch (result)
            {
                case MessageBoxResult.Yes:
                    try
                    {
                        Process.Start(new ProcessStartInfo
                        {
                            FileName = "https://cran.r-project.org/bin/windows/base/",
                            UseShellExecute = true
                        });
                        MessageBox.Show(
                            "R download page opened in your browser.\n\n" +
                            "After installing R, restart this application or use 'R Path Settings' to configure the path.",
                            "R Installation",
                            MessageBoxButton.OK,
                            MessageBoxImage.Information);
                    }
                    catch (Exception ex)
                    {
                        MessageBox.Show($"Error opening browser: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                    }
                    break;
                case MessageBoxResult.No:
                    SettingsButton_Click(null, null);
                    break;
            }
        }
        private void LoadSettings()
        {
            try
            {
                if (File.Exists(settingsFilePath))
                {
                    string[] lines = File.ReadAllLines(settingsFilePath);
                    foreach (string line in lines)
                    {
                        if (line.StartsWith("RPath="))
                        {
                            rExecutablePath = line.Substring(6);
                        }
                        else if (line.StartsWith("BackgroundImage="))
                        {
                            BackgroundImagePath = line.Substring(16);
                        }
                    }
                }
            }
            catch
            {
                // If there's an error loading settings, just use defaults
            }
        }
        private void SaveSettings()
        {
            try
            {
                using (StreamWriter writer = new StreamWriter(settingsFilePath))
                {
                    writer.WriteLine($"RPath={rExecutablePath}");
                    writer.WriteLine($"BackgroundImage={backgroundImagePath ?? ""}");
                }
            }
            catch
            {
                // If there's an error saving settings, just ignore it
            }
        }
        private void OnPropertyChanged(string propertyName)
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(propertyName));
        }
        private void UpdateBackground()
        {
            var mainGrid = this.Content as Grid;
            if (mainGrid == null) return;
            if (string.IsNullOrEmpty(BackgroundImagePath) || !File.Exists(BackgroundImagePath))
            {
                var gradientBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromRgb(240, 248, 255), 0),
                        new GradientStop(Color.FromRgb(230, 240, 250), 0.5),
                        new GradientStop(Color.FromRgb(220, 232, 245), 1)
                    }
                };
                mainGrid.Background = gradientBrush;
                return;
            }
            try
            {
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.UriSource = new Uri(BackgroundImagePath);
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.EndInit();
                var brush = new ImageBrush(bitmap)
                {
                    Stretch = Stretch.UniformToFill,
                    Opacity = 0.85,
                    TileMode = TileMode.None
                };
                mainGrid.Background = brush;
            }
            catch
            {
                var gradientBrush = new LinearGradientBrush
                {
                    StartPoint = new Point(0, 0),
                    EndPoint = new Point(1, 1),
                    GradientStops = new GradientStopCollection
                    {
                        new GradientStop(Color.FromRgb(240, 248, 255), 0),
                        new GradientStop(Color.FromRgb(230, 240, 250), 0.5),
                        new GradientStop(Color.FromRgb(220, 232, 245), 1)
                    }
                };
                mainGrid.Background = gradientBrush;
            }
        }
        private void AddNewTab()
        {
            var newTab = new TabItem();
            var headerPanel = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                VerticalAlignment = VerticalAlignment.Center
            };
            var nameBlock = new TextBlock
            {
                Text = $"Untitled {newTabCounter++}",
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0),
                FontWeight = FontWeights.Medium
            };
            var closeButton = new Button
            {
                Content = "✕",
                Width = 16,
                Height = 16,
                Padding = new Thickness(0),
                Margin = new Thickness(0),
                VerticalAlignment = VerticalAlignment.Center,
                Background = Brushes.Transparent,
                BorderBrush = Brushes.Transparent,
                Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170)),
                FontSize = 10,
                FontWeight = FontWeights.Bold,
                Cursor = Cursors.Hand,
                ToolTip = "Close tab"
            };
            closeButton.MouseEnter += (s, e) =>
            {
                closeButton.Background = new SolidColorBrush(Color.FromRgb(220, 53, 69));
                closeButton.Foreground = Brushes.White;
            };
            closeButton.MouseLeave += (s, e) =>
            {
                closeButton.Background = Brushes.Transparent;
                closeButton.Foreground = new SolidColorBrush(Color.FromRgb(170, 170, 170));
            };
            closeButton.Click += (s, e) =>
            {
                e.Handled = true;
                CloseTab(newTab);
            };
            nameBlock.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 2)
                {
                    e.Handled = true;
                    RenameTab(newTab, nameBlock);
                }
            };
            headerPanel.Children.Add(nameBlock);
            headerPanel.Children.Add(closeButton);
            newTab.Header = headerPanel;
            newTab.Tag = new CodeDocument
            {
                FilePath = null,
                Content = "",
                IsModified = false
            };
            CodeTabs.Add(newTab);
            CodeTabsTabControl.SelectedItem = newTab;
            activeTab = newTab;
            LoadTabContent(newTab);
        }
        private void RenameTab(TabItem tab, TextBlock nameBlock)
        {
            var inputDialog = new RenameTabDialog(nameBlock.Text);
            if (inputDialog.ShowDialog() == true)
            {
                nameBlock.Text = inputDialog.NewName;
                var document = (CodeDocument)tab.Tag;
                if (document.IsModified && !nameBlock.Text.EndsWith(" *"))
                {
                    nameBlock.Text += " *";
                }
            }
        }
        private void CloseTab(TabItem tab)
        {
            var document = (CodeDocument)tab.Tag;
            if (document.IsModified)
            {
                var headerPanel = tab.Header as StackPanel;
                var nameBlock = headerPanel?.Children.OfType<TextBlock>().FirstOrDefault();
                string tabName = nameBlock?.Text?.Replace(" *", "") ?? "Untitled";
                var result = MessageBox.Show(
                    $"Do you want to save changes to {tabName}?",
                    "Unsaved Changes",
                    MessageBoxButton.YesNoCancel,
                    MessageBoxImage.Question);
                if (result == MessageBoxResult.Yes)
                {
                    SaveTabContent(tab);
                }
                else if (result == MessageBoxResult.Cancel)
                {
                    return;
                }
            }
            CodeTabs.Remove(tab);
            if (CodeTabs.Count == 0)
            {
                AddNewTab();
            }
            else if (activeTab == tab)
            {
                activeTab = CodeTabs.LastOrDefault();
                if (activeTab != null)
                {
                    CodeTabsTabControl.SelectedItem = activeTab;
                }
            }
        }
        private void AttachTabHeaderEvents(TabItem tabItem)
        {
            var header = tabItem.Header as string;
            var tabContent = FindTabHeaderContent(tabItem);
            if (tabContent is StackPanel stackPanel)
            {
                foreach (var child in stackPanel.Children)
                {
                    if (child is TextBlock textBlock)
                    {
                        textBlock.MouseLeftButtonDown += (s, e) =>
                        {
                            if (e.ClickCount == 2)
                            {
                                string currentName = tabItem.Header.ToString();
                                var inputDialog = new RenameTabDialog(currentName);
                                if (inputDialog.ShowDialog() == true)
                                {
                                    tabItem.Header = inputDialog.NewName;
                                }
                            }
                            else
                            {
                                CodeTabsTabControl.SelectedItem = tabItem;
                            }
                        };
                    }
                }
            }
        }
        private object FindTabHeaderContent(TabItem tabItem)
        {
            // Try to get the header content from the visual tree
            return tabItem.Content ?? tabItem.Header;
        }
        private void LoadTabContent(TabItem tab)
        {
            var document = (CodeDocument)tab.Tag;
            if (!string.IsNullOrEmpty(document.Content))
            {
                CodeEditor.Text = document.Content;
            }
            else
            {
                CodeEditor.Text = "# Welcome to R Code Runner Pro!\n# Enter your R code below and press F5 or click Run to execute\n\n# Example with user input:\nif (exists(\"user_inputs\") && length(user_inputs) >= 1) {\n  num1 <- as.numeric(user_inputs[1])\n} else {\n  num1 <- as.numeric(readline(prompt = \"Enter first number: \"))\n}\n\nif (exists(\"user_inputs\") && length(user_inputs) >= 2) {\n  num2 <- as.numeric(user_inputs[2])\n} else {\n  num2 <- as.numeric(readline(prompt = \"Enter second number: \"))\n}\n\n# Addition\nsum_result <- num1 + num2\ncat(\"The sum is:\", sum_result, \"\\n\")\n\n# Multiplication\nmul_result <- num1 * num2\ncat(\"The multiplication is:\", mul_result, \"\\n\")";
            }
            document.IsModified = false;
        }
        private void CloseTab_Click(object sender, RoutedEventArgs e)
        {
            var tab = (TabItem)((Button)sender).Tag;
            CloseTab(tab);
        }
        private void CloseCurrentTab()
        {
            if (activeTab != null)
            {
                CloseTab(activeTab);
            }
        }
        private void CodeTabsTabControl_SelectionChanged(object sender, SelectionChangedEventArgs e)
        {
            if (CodeTabsTabControl.SelectedItem is TabItem selectedTab)
            {
                // Save current tab content before switching
                if (activeTab != null)
                {
                    var currentDocument = (CodeDocument)activeTab.Tag;
                    currentDocument.Content = CodeEditor.Text;
                }
                activeTab = selectedTab;
                LoadTabContent(selectedTab);
            }
        }
        private void CodeEditor_TextChanged(object sender, TextChangedEventArgs e)
        {
            if (activeTab != null)
            {
                var document = (CodeDocument)activeTab.Tag;
                document.Content = CodeEditor.Text;
                if (!document.IsModified)
                {
                    document.IsModified = true;
                    UpdateTabHeader(activeTab, true);
                }
            }
        }
        private void UpdateTabHeader(TabItem tab, bool isModified)
        {
            var headerPanel = tab.Header as StackPanel;
            var nameBlock = headerPanel?.Children.OfType<TextBlock>().FirstOrDefault();
            if (nameBlock != null)
            {
                string baseName = nameBlock.Text.Replace(" *", "");
                nameBlock.Text = isModified ? baseName + " *" : baseName;
            }
        }
        private void CodeEditor_SelectionChanged(object sender, RoutedEventArgs e)
        {
            int line = CodeEditor.GetLineIndexFromCharacterIndex(CodeEditor.CaretIndex) + 1;
            int column = CodeEditor.CaretIndex - CodeEditor.GetCharacterIndexFromLineIndex(line - 1) + 1;
            LineColumnIndicator.Text = $"Line: {line}, Column: {column}";
        }
        private void CodeEditor_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.F5)
            {
                e.Handled = true;
                _ = ExecuteCurrentCode();
            }
        }
        private async Task ExecuteCurrentCode()
        {
            if (activeTab != null)
            {
                await ExecuteRCode(CodeEditor.Text);
            }
        }
        private double plotZoom = 1.0;
        private void ZoomInPlotButton_Click(object sender, RoutedEventArgs e)
        {
            plotZoom += 0.2;
            UpdatePlotZoom();
        }
        private void ZoomOutPlotButton_Click(object sender, RoutedEventArgs e)
        {
            plotZoom = Math.Max(0.2, plotZoom - 0.2);
            UpdatePlotZoom();
        }
        private void UpdatePlotZoom()
        {
            if (PlotDisplay != null)
            {
                PlotDisplay.LayoutTransform = new ScaleTransform(plotZoom, plotZoom);
            }
        }
        private void DisplayPlot(string plotPath)
        {
            try
            {
                currentPlotPath = plotPath;
                // Always clear previous image source to force reload
                PlotDisplay.Source = null;
                GC.Collect();
                GC.WaitForPendingFinalizers();
                if (!File.Exists(plotPath))
                {
                    OutputDisplay.Text += "\nError: Plot file does not exist.\n";
                    OutputTabControl.SelectedIndex = 0;
                    return;
                }
                var fileInfo = new FileInfo(plotPath);
                if (fileInfo.Length == 0)
                {
                    OutputDisplay.Text += "\nError: Plot file is empty.\n";
                    OutputTabControl.SelectedIndex = 0;
                    return;
                }
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.UriSource = new Uri(plotPath);
                bitmap.CreateOptions = BitmapCreateOptions.IgnoreImageCache;
                bitmap.EndInit();
                if (bitmap.Width > 0 && bitmap.Height > 0)
                {
                    PlotDisplay.Source = bitmap;
                    UpdatePlotZoom();
                    OutputTabControl.SelectedIndex = 1;
                }
                else
                {
                    OutputDisplay.Text += "\nError: Plot image is invalid or corrupted.\n";
                    OutputTabControl.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                OutputDisplay.Text += $"\nError displaying plot: {ex.Message}\n";
                OutputTabControl.SelectedIndex = 0;
            }
        }
        private async Task ExecuteRCode(string code)
        {
            if (string.IsNullOrWhiteSpace(code))
            {
                OutputDisplay.Text = "No code to execute.\n";
                UpdateExecutionStatus("No code", "#FFFFC107");
                OutputTabControl.SelectedIndex = 0; // Show console tab
                return;
            }
            UpdateExecutionStatus("Executing...", "#FF0078D4");
            OutputDisplay.Text = "Executing R code...\n\n";
            string tempDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "RCodeRunner");
            if (!Directory.Exists(tempDir))
                Directory.CreateDirectory(tempDir);
            string plotPath = System.IO.Path.Combine(tempDir, "plot.png");
            if (File.Exists(plotPath))
            {
                try { File.Delete(plotPath); } catch { }
            }

            // Check if the code contains readline calls
            bool hasReadline = code.Contains("readline(");
            List<string> userInputs = new List<string>();
            List<string> prompts = new List<string>();

            if (hasReadline)
            {
                // Extract prompts from the code
                var regex = new Regex(@"readline\s*\(\s*prompt\s*=\s*""([^""]*)""");
                var matches = regex.Matches(code);

                foreach (Match match in matches)
                {
                    prompts.Add(match.Groups[1].Value);
                }

                // If we found prompts, get input from user
                if (prompts.Count > 0)
                {
                    OutputDisplay.Text += "This script requires user input:\n";

                    foreach (var prompt in prompts)
                    {
                        // Show input dialog on UI thread
                        string input = await Application.Current.Dispatcher.InvokeAsync(() =>
                        {
                            InputDialog dialog = new InputDialog(prompt);
                            return dialog.ShowDialog() == true ? dialog.InputValue : null;
                        });

                        if (input == null)
                        {
                            OutputDisplay.Text += "\nExecution cancelled by user.\n";
                            UpdateExecutionStatus("Cancelled", "#FFDC3545");
                            return;
                        }

                        userInputs.Add(input);
                        OutputDisplay.Text += $"{prompt} {input}\n";
                    }

                    OutputDisplay.Text += "\n";
                }
            }

            // Prepare the R code with user inputs
            string wrappedCode;
            if (userInputs.Count > 0)
            {
                // Convert user inputs to R format (escape quotes)
                string inputsR = string.Join(", ", userInputs.Select(i => $"\"{i.Replace("\"", "\\\"")}\""));
                wrappedCode = $@"
                    user_inputs <- c({inputsR})
                    input_index <- 1
                    readline <- function(prompt = '') {{
                        if (input_index <= length(user_inputs)) {{
                            value <- user_inputs[input_index]
                            input_index <<- input_index + 1
                            cat(prompt, value, '\n', sep='')
                            value
                        }} else {{
                            stop('Not enough inputs provided')
                        }}
                    }}
                    png('{plotPath.Replace("\\", "/")}', width = 800, height = 600)
                    {code}
                    dev.off()
                ";
            }
            else
            {
                wrappedCode = $@"
                    png('{plotPath.Replace("\\", "/")}', width = 800, height = 600)
                    {code}
                    dev.off()
                ";
            }

            try
            {
                await File.WriteAllTextAsync(tempScriptPath, wrappedCode);
                if (!File.Exists(rExecutablePath))
                {
                    OutputDisplay.Text += $"Error: R executable not found at: {rExecutablePath}\n";
                    OutputDisplay.Text += "Please check the R installation path in Settings.\n";
                    UpdateExecutionStatus("R not found", "#FFDC3545");
                    OutputTabControl.SelectedIndex = 0; // Show console tab
                    return;
                }
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = rExecutablePath,
                    Arguments = $"--vanilla --slave \"{tempScriptPath}\"",
                    UseShellExecute = false,
                    RedirectStandardOutput = true,
                    RedirectStandardError = true,
                    CreateNoWindow = true,
                    StandardOutputEncoding = Encoding.UTF8,
                    StandardErrorEncoding = Encoding.UTF8
                };
                DateTime startTime = DateTime.Now;
                using (Process process = Process.Start(startInfo))
                {
                    if (process != null)
                    {
                        Task<string> outputTask = process.StandardOutput.ReadToEndAsync();
                        Task<string> errorTask = process.StandardError.ReadToEndAsync();
                        await process.WaitForExitAsync();
                        string output = await outputTask;
                        string error = await errorTask;
                        DateTime endTime = DateTime.Now;
                        TimeSpan executionTime = endTime - startTime;
                        OutputDisplay.Text = "";
                        if (!string.IsNullOrEmpty(output))
                        {
                            OutputDisplay.Text += "=== OUTPUT ===\n" + output + "\n";
                        }
                        if (!string.IsNullOrEmpty(error))
                        {
                            OutputDisplay.Text += "=== ERRORS/WARNINGS ===\n" + error + "\n";
                        }
                        if (string.IsNullOrEmpty(output) && string.IsNullOrEmpty(error))
                        {
                            OutputDisplay.Text += "Code executed successfully with no output.\n";
                        }
                        OutputDisplay.Text += $"\n=== EXECUTION COMPLETED ===\n";
                        OutputDisplay.Text += $"Exit Code: {process.ExitCode}\n";
                        OutputDisplay.Text += $"Execution Time: {executionTime.TotalMilliseconds:F0} ms\n";
                        OutputDisplay.Text += $"Completed at: {endTime:HH:mm:ss}\n";
                        // Detect if code contains plot commands
                        bool containsPlot = code.IndexOf("plot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            code.IndexOf("hist", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            code.IndexOf("barplot", StringComparison.OrdinalIgnoreCase) >= 0 ||
                                            code.IndexOf("image", StringComparison.OrdinalIgnoreCase) >= 0;
                        if (containsPlot && File.Exists(plotPath) && new FileInfo(plotPath).Length > 0)
                        {
                            DisplayPlot(plotPath);
                        }
                        else
                        {
                            OutputTabControl.SelectedIndex = 0; // Show console tab only
                        }
                        if (process.ExitCode == 0)
                        {
                            UpdateExecutionStatus("Completed successfully", "#FF68D391");
                        }
                        else
                        {
                            UpdateExecutionStatus($"Completed with errors (Exit: {process.ExitCode})", "#FFDC3545");
                        }
                    }
                }
            }
            catch (Exception ex)
            {
                OutputDisplay.Text += $"Error executing R code: {ex.Message}\n";
                UpdateExecutionStatus("Execution failed", "#FFDC3545");
                OutputTabControl.SelectedIndex = 0; // Show console tab
            }
        }
        private void CreateMessagePlot(string plotPath, string message)
        {
            try
            {
                // Create a simple R script to generate a message plot
                string messageScript = $@"
            png('{plotPath.Replace("\\", "/")}', width = 800, height = 600, res = 100)
            plot.new()
            text(0.5, 0.5, '{message}', cex = 2, col = 'blue')
            dev.off()
        ";
                string messageScriptPath = System.IO.Path.Combine(System.IO.Path.GetDirectoryName(plotPath), "message_script.R");
                File.WriteAllText(messageScriptPath, messageScript);
                ProcessStartInfo startInfo = new ProcessStartInfo
                {
                    FileName = rExecutablePath,
                    Arguments = $"--vanilla --slave \"{messageScriptPath}\"",
                    UseShellExecute = false,
                    CreateNoWindow = true
                };
                using (Process process = Process.Start(startInfo))
                {
                    process.WaitForExit();
                }
            }
            catch (Exception ex)
            {
                Debug.WriteLine($"Error creating message plot: {ex.Message}");
            }
        }
        private async void RunButton_Click(object sender, RoutedEventArgs e)
        {
            await ExecuteCurrentCode();
        }
        private void ClearButton_Click(object sender, RoutedEventArgs e)
        {
            OutputDisplay.Clear();
            OutputDisplay.Text = "Output cleared.\n";
            UpdateExecutionStatus("Ready", "#FF68D391");
        }
        private void SettingsButton_Click(object sender, RoutedEventArgs e)
        {
            RPathSettingsWindow settingsWindow = new RPathSettingsWindow(rExecutablePath);
            if (settingsWindow.ShowDialog() == true)
            {
                rExecutablePath = settingsWindow.RExecutablePath;
                UpdateStatusBar();
                SaveSettings();
            }
        }
        private void BackgroundSettingsButton_Click(object sender, RoutedEventArgs e)
        {
            BackgroundSettingsWindow settingsWindow = new BackgroundSettingsWindow(BackgroundImagePath);
            if (settingsWindow.ShowDialog() == true)
            {
                BackgroundImagePath = settingsWindow.BackgroundImagePath;
            }
        }
        private void NewTabButton_Click(object sender, RoutedEventArgs e)
        {
            AddNewTab();
        }
        private void SaveButton_Click(object sender, RoutedEventArgs e)
        {
            SaveCurrentTab();
        }
        private void SaveCurrentTab()
        {
            if (activeTab != null)
            {
                SaveTabContent(activeTab);
            }
        }
        private void SaveTabContent(TabItem tab)
        {
            var document = (CodeDocument)tab.Tag;
            Microsoft.Win32.SaveFileDialog dialog = new Microsoft.Win32.SaveFileDialog
            {
                Filter = "R Script Files (*.R)|*.R|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                DefaultExt = ".R",
                Title = "Save R Script"
            };
            if (!string.IsNullOrEmpty(document.FilePath))
            {
                dialog.FileName = document.FilePath;
            }
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    string content = tab == activeTab ? CodeEditor.Text : document.Content;
                    File.WriteAllText(dialog.FileName, content);
                    document.FilePath = dialog.FileName;
                    document.IsModified = false;
                    string fileName = System.IO.Path.GetFileName(dialog.FileName);
                    var headerPanel = tab.Header as StackPanel;
                    var nameBlock = headerPanel?.Children.OfType<TextBlock>().FirstOrDefault();
                    if (nameBlock != null)
                    {
                        nameBlock.Text = fileName;
                    }
                    UpdateExecutionStatus("File saved successfully", "#FF68D391");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error saving file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void LoadButton_Click(object sender, RoutedEventArgs e)
        {
            Microsoft.Win32.OpenFileDialog dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "R Script Files (*.R)|*.R|Text Files (*.txt)|*.txt|All Files (*.*)|*.*",
                Title = "Load R Script"
            };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    AddNewTab();
                    var document = (CodeDocument)activeTab.Tag;
                    string content = File.ReadAllText(dialog.FileName);
                    CodeEditor.Text = content;
                    document.Content = content;
                    document.FilePath = dialog.FileName;
                    document.IsModified = false;
                    activeTab.Header = System.IO.Path.GetFileName(dialog.FileName);
                    UpdateExecutionStatus("File loaded successfully", "#FF68D391");
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error loading file: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void UpdateStatusBar()
        {
            RPathStatus.Text = rExecutablePath;
            bool rExists = File.Exists(rExecutablePath);
            StatusText.Text = rExists ? "Ready" : "R not found";
            StatusText.Foreground = new SolidColorBrush(rExists ? Color.FromRgb(25, 135, 84) : Color.FromRgb(220, 53, 69));
        }
        private void UpdateExecutionStatus(string status, string color)
        {
            ExecutionStatus.Text = status;
            ExecutionStatus.Foreground = new SolidColorBrush((Color)ColorConverter.ConvertFromString(color));
        }
        private void UpdateSessionStatus(string status)
        {
            SessionStatus.Text = status;
            SessionStatus.Foreground = new SolidColorBrush(Color.FromRgb(0, 120, 212));
        }
        protected override void OnClosed(EventArgs e)
        {
            SaveCurrentSessionToDatabase();
            try
            {
                dbConnection?.Close();
                dbConnection?.Dispose();
                if (File.Exists(tempScriptPath))
                    File.Delete(tempScriptPath);
            }
            catch { }
            base.OnClosed(e);
        }
        private string currentPlotPath;
        private void SavePlotButton_Click(object sender, RoutedEventArgs e)
        {
            if (string.IsNullOrEmpty(currentPlotPath) || !File.Exists(currentPlotPath))
            {
                MessageBox.Show("No plot to save.", "Save Plot", MessageBoxButton.OK, MessageBoxImage.Information);
                return;
            }
            SaveFileDialog dialog = new SaveFileDialog
            {
                Filter = "PNG Files (*.png)|*.png|JPEG Files (*.jpg)|*.jpg|All Files (*.*)|*.*",
                DefaultExt = ".png",
                Title = "Save Plot"
            };
            if (dialog.ShowDialog() == true)
            {
                try
                {
                    File.Copy(currentPlotPath, dialog.FileName, true);
                    MessageBox.Show("Plot saved successfully.", "Save Plot", MessageBoxButton.OK, MessageBoxImage.Information);
                }
                catch (Exception ex)
                {
                    MessageBox.Show($"Error saving plot: {ex.Message}", "Error", MessageBoxButton.OK, MessageBoxImage.Error);
                }
            }
        }
        private void ClearPlotButton_Click(object sender, RoutedEventArgs e)
        {
            PlotDisplay.Source = null;
            currentPlotPath = null;
        }
        private void TabHeader_MouseDoubleClick(object sender, MouseButtonEventArgs e)
        {
            var textBlock = sender as TextBlock;
            if (textBlock == null) return;
            var tabItem = FindParent<TabItem>(textBlock);
            if (tabItem == null) return;
            string currentName = tabItem.Header.ToString();
            var inputDialog = new RenameTabDialog(currentName);
            if (inputDialog.ShowDialog() == true)
            {
                tabItem.Header = inputDialog.NewName;
            }
        }
        private void TabHeader_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            // Optional: select tab on single click
            var textBlock = sender as TextBlock;
            if (textBlock == null) return;
            var tabItem = FindParent<TabItem>(textBlock);
            if (tabItem != null)
            {
                CodeTabsTabControl.SelectedItem = tabItem;
            }
        }
        private static T FindParent<T>(DependencyObject child) where T : DependencyObject
        {
            DependencyObject parentObject = VisualTreeHelper.GetParent(child);
            if (parentObject == null) return null;
            T parent = parentObject as T;
            if (parent != null)
                return parent;
            else
                return FindParent<T>(parentObject);
        }
        private void MinimizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState.Minimized;
        }
        private void MaximizeButton_Click(object sender, RoutedEventArgs e)
        {
            WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
        }
        private void CloseButton_Click(object sender, RoutedEventArgs e)
        {
            Close();
        }
        private void TitleBar_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
        {
            if (e.ClickCount == 2)
            {
                MaximizeButton_Click(sender, e);
            }
            else
            {
                DragMove();
            }
        }
        private void EditorBackgroundButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp|All Files|*.*",
                Title = "Select Editor Background Image"
            };
            if (dialog.ShowDialog() == true)
            {
                var brush = new ImageBrush(new BitmapImage(new Uri(dialog.FileName)))
                {
                    Stretch = Stretch.UniformToFill,
                    Opacity = 0.85
                };
                EditorBorder.Background = brush;
            }
        }
        private void OutputBackgroundButton_Click(object sender, RoutedEventArgs e)
        {
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Filter = "Image Files|*.jpg;*.jpeg;*.png;*.bmp|All Files|*.*",
                Title = "Select Output Background Image"
            };
            if (dialog.ShowDialog() == true)
            {
                var brush = new ImageBrush(new BitmapImage(new Uri(dialog.FileName)))
                {
                    Stretch = Stretch.UniformToFill,
                    Opacity = 0.85
                };
                OutputBorder.Background = brush;
            }
        }
    }

    public class CodeDocument
    {
        public string FilePath { get; set; }
        public string Content { get; set; }
        public bool IsModified { get; set; }
        public bool IsActive { get; set; }
    }
    // Command implementation for key bindings
    public class RelayCommand : ICommand
    {
        private readonly Action _execute;
        private readonly Func<bool> _canExecute;
        public RelayCommand(Action execute, Func<bool> canExecute = null)
        {
            _execute = execute ?? throw new ArgumentNullException(nameof(execute));
            _canExecute = canExecute;
        }
        public event EventHandler CanExecuteChanged
        {
            add { CommandManager.RequerySuggested += value; }
            remove { CommandManager.RequerySuggested -= value; }
        }
        public bool CanExecute(object parameter) => _canExecute?.Invoke() ?? true;
        public void Execute(object parameter) => _execute();
    }
}