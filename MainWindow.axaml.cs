using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Linq;
using Microsoft.EntityFrameworkCore;
using SystemLogin.Domain;
using SystemLogin.Hardware;
using SystemLogin.RobotScripts;


namespace SystemLogin;

public partial class MainWindow : Window
{
    private AccountService _accountService;
    private AppDbContext _appDbContext;
    private CustomerService _customerService;
    private OrderService _orderService;
    private Account? _currentAccount;

    private readonly ObservableCollection<Customer> _customers = new();
    private readonly ObservableCollection<OrderViewModel> _orders = new();
    private ComboBox? _orderCustomerComboBox;
    private TextBox? _redQuantityTextBox;
    private TextBox? _greenQuantityTextBox;
    private TextBox? _blueQuantityTextBox;
    private TextBox? _yellowQuantityTextBox;
    private Button? _createAndSortOrderButton;
    private TextBox? _customerNameTextBox;
    private TextBox? _customerAddressTextBox;
    private Button? _createCustomerButton;
    private DataGrid? _customersGrid;
    private StackPanel? _customerCreatePanel;
    private DataGrid? _ordersGrid;
    private Button? _refreshOrdersButton;
    private Button? _sortOrderButton;
    private OrderViewModel? _selectedOrder;

    private Robot? _robotConnection;
    private TextBox? _robotIpTextBox;
    private TextBox? _dashboardPortTextBox;
    private TextBox? _urscriptPortTextBox;
    private TextBox? _scriptPathTextBox;
    private Button? _browseScriptButton;
    private Button? _connectRobotButton;
    private Button? _disconnectRobotButton;
    private Button? _sendScriptButton;
    private TextBlock? _robotConnectionStatusText;

    public MainWindow()
    {
        InitializeComponent();
        _robotIpTextBox = this.FindControl<TextBox>("RobotIpTextBox");
        _dashboardPortTextBox = this.FindControl<TextBox>("DashboardPortTextBox");
        _urscriptPortTextBox = this.FindControl<TextBox>("UrscriptPortTextBox");
        _scriptPathTextBox = this.FindControl<TextBox>("ScriptPathTextBox");
        _browseScriptButton = this.FindControl<Button>("BrowseScriptButton");
        _connectRobotButton = this.FindControl<Button>("ConnectRobotButton");
        _disconnectRobotButton = this.FindControl<Button>("DisconnectRobotButton");
        _sendScriptButton = this.FindControl<Button>("SendScriptButton");
        _robotConnectionStatusText = this.FindControl<TextBlock>("RobotConnectionStatusText");
        _customerNameTextBox = this.FindControl<TextBox>("CustomerNameTextBox");
        _customerAddressTextBox = this.FindControl<TextBox>("CustomerAddressTextBox");
        _createCustomerButton = this.FindControl<Button>("CreateCustomerButton");
        _customersGrid = this.FindControl<DataGrid>("CustomersGrid");
        _customerCreatePanel = this.FindControl<StackPanel>("CustomerCreatePanel");
        _ordersGrid = this.FindControl<DataGrid>("OrdersGrid");
        _refreshOrdersButton = this.FindControl<Button>("RefreshOrdersButton");
        _sortOrderButton = this.FindControl<Button>("SortOrderButton");
        _orderCustomerComboBox = this.FindControl<ComboBox>("OrderCustomerComboBox");
        _redQuantityTextBox = this.FindControl<TextBox>("RedQuantityTextBox");
        _greenQuantityTextBox = this.FindControl<TextBox>("GreenQuantityTextBox");
        _blueQuantityTextBox = this.FindControl<TextBox>("BlueQuantityTextBox");
        _yellowQuantityTextBox = this.FindControl<TextBox>("YellowQuantityTextBox");
        _createAndSortOrderButton = this.FindControl<Button>("CreateAndSortOrderButton");

        if (_browseScriptButton != null) _browseScriptButton.Click += async (_, __) => await BrowseScriptAsync();
        if (_connectRobotButton != null) _connectRobotButton.Click += async (_, __) => await ConnectRobotAsync();
        if (_disconnectRobotButton != null) _disconnectRobotButton.Click += (_, __) => DisconnectRobot();
        if (_sendScriptButton != null) _sendScriptButton.Click += async (_, __) => await SendScriptAsync();
        if (_createCustomerButton != null) _createCustomerButton.Click += async (_, __) => await CreateCustomerAsync();
        if (_refreshOrdersButton != null) _refreshOrdersButton.Click += async (_, __) => await LoadOrdersAsync();
        if (_sortOrderButton != null) _sortOrderButton.Click += async (_, __) => await SortSelectedOrderAsync();
        if (_createAndSortOrderButton != null) _createAndSortOrderButton.Click += async (_, __) => await CreateAndSortOrderAsync();
        if (_ordersGrid != null) _ordersGrid.SelectionChanged += (_, __) => UpdateOrderSelection();
        DataContext = this;

        foreach (TabItem item in TabControl.Items)
            item.IsVisible = false;
        LoginTab.IsVisible = true;

        InitializeServices();
        Loaded += OnLoaded;
        InitializeRobotControls();
        InitializeCustomerControls();
    }

    private async void OnLoaded(object? sender, RoutedEventArgs e)
    {
        if (await EnsureDatabaseCreatedWithExampleDataAsync())
            _log("Customer data did not exist. So I created default customers.");

        if (_appDbContext != null)
        {
            await _appDbContext.EnsureSchemaAsync();
            await LoadCustomersAsync();
            await LoadOrdersAsync();
        }
    }

    private void _log(string s)
    {
        var now = DateTime.Now.ToString("yy-MM-dd HH:mm:ss");
        LogOutput.Text += $"{now} | {s}\n";
    }
private void UiLog(string message)
{
    Dispatcher.UIThread.Post(() => _log(message));
}

private void InitializeRobotControls()
{
    _robotConnection = new Robot();

    if (_robotIpTextBox != null) _robotIpTextBox.Text = _robotConnection.IpAddress;
    if (_dashboardPortTextBox != null) _dashboardPortTextBox.Text = _robotConnection.DashboardPort.ToString();
    if (_urscriptPortTextBox != null) _urscriptPortTextBox.Text = _robotConnection.UrscriptPort.ToString();

        if (_scriptPathTextBox != null)
            _scriptPathTextBox.Text = SystemLogin.RobotScripts.RobotScriptCatalog.SorterColorPath;

    UpdateRobotConnectionUi(false);
}

private void UpdateRobotConnectionUi(bool connected)
{
    if (_robotConnectionStatusText != null)
        _robotConnectionStatusText.Text = connected ? "Connection: Connected" : "Connection: Disconnected";

    if (_connectRobotButton != null) _connectRobotButton.IsEnabled = !connected;
    if (_disconnectRobotButton != null) _disconnectRobotButton.IsEnabled = connected;
    if (_sendScriptButton != null) _sendScriptButton.IsEnabled = connected;
}

private bool TryReadRobotSettings(out string ipAddress, out int dashboardPort, out int urscriptPort)
{
    ipAddress = _robotIpTextBox?.Text?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(ipAddress))
    {
        UiLog("[Robot] IP address is required.");
        dashboardPort = 0;
        urscriptPort = 0;
        return false;
    }

    if (!int.TryParse(_dashboardPortTextBox?.Text, out dashboardPort))
    {
        UiLog("[Robot] Invalid dashboard port.");
        urscriptPort = 0;
        return false;
    }

    if (!int.TryParse(_urscriptPortTextBox?.Text, out urscriptPort))
    {
        UiLog("[Robot] Invalid URScript port.");
        return false;
    }

    return true;
}

private async Task ConnectRobotAsync()
{
    if (_robotConnection == null)
        _robotConnection = new Robot();

    if (!TryReadRobotSettings(out var ipAddress, out var dashboardPort, out var urscriptPort))
        return;

    _robotConnection.IpAddress = ipAddress;
    _robotConnection.DashboardPort = dashboardPort;
    _robotConnection.UrscriptPort = urscriptPort;

    try
    {
        await Task.Run(() => _robotConnection.Connect());
        UiLog($"[Robot] Connected to {ipAddress}:{dashboardPort}/{urscriptPort}.");
        UpdateRobotConnectionUi(true);
    }
    catch (Exception ex)
    {
        UiLog("[Robot] Connect error: " + ex.Message);
        UpdateRobotConnectionUi(false);
    }
}

private void DisconnectRobot()
{
    if (_robotConnection == null)
        return;

    _robotConnection.Disconnect();
    UiLog("[Robot] Disconnected.");
    UpdateRobotConnectionUi(false);
}

private async Task SendScriptAsync()
{
    if (_robotConnection == null || !_robotConnection.Connected)
    {
        UiLog("[Robot] Not connected.");
        return;
    }

    var path = _scriptPathTextBox?.Text?.Trim() ?? string.Empty;
    if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
    {
        UiLog("[Robot] Script file not found.");
        return;
    }

    try
    {
        await Task.Run(() => _robotConnection.SendUrscriptFile(path));
        UiLog("[Robot] Script sent.");
    }
    catch (Exception ex)
    {
        UiLog("[Robot] Send error: " + ex.Message);
    }
}

private async Task BrowseScriptAsync()
{
    var dialog = new OpenFileDialog
    {
        AllowMultiple = false,
        Title = "Select URScript file"
    };

    dialog.Filters = new List<FileDialogFilter>
    {
        new() { Name = "URScript", Extensions = { "script", "urscript", "txt", "cs" } },
        new() { Name = "All files", Extensions = { "*" } }
    };

    var result = await dialog.ShowAsync(this);
    if (result == null || result.Length == 0)
        return;

    if (_scriptPathTextBox != null)
        _scriptPathTextBox.Text = result[0];
}


    private void InitializeServices()
    {
        _appDbContext?.Dispose();
        // Because InitializeServices() can not only be called from the constructor but also from another method

        _appDbContext = new AppDbContext();
        _accountService = new AccountService(_appDbContext, new PasswordHasher());
        _customerService = new CustomerService(_appDbContext);
        _orderService = new OrderService(_appDbContext);
    }

    private async void RecreateDatabaseButton_OnClick(object? sender, RoutedEventArgs e)
    {
        await _appDbContext.Database.EnsureDeletedAsync();
        await EnsureDatabaseCreatedWithExampleDataAsync();
        await _appDbContext.EnsureSchemaAsync();
        await LoadCustomersAsync();
        await LoadOrdersAsync();
    }

    public async Task<bool> EnsureDatabaseCreatedWithExampleDataAsync()
    {
        var databaseIsCreated = await _appDbContext.Database.EnsureCreatedAsync();
        await _appDbContext.EnsureSchemaAsync();

        InitializeServices();
        if (!await _appDbContext.Accounts.AnyAsync())
        {
            await _accountService.NewAccountAsync("admin", "admin", true);
            await _accountService.NewAccountAsync("user", "user");
        }

        var adminAccount = await _accountService.GetAccountAsync("admin");

        if (!await _appDbContext.Customers.AnyAsync())
        {
            _appDbContext.Customers.AddRange(
                new Customer { Name = "Lego Masters", Address = "Brick Road 1", AccountId = adminAccount.Id },
                new Customer { Name = "Toy Planet", Address = "Galaxy Street 5", AccountId = adminAccount.Id }
            );
            await _appDbContext.SaveChangesAsync();
        }

        if (!await _appDbContext.Products.AnyAsync())
        {
            _appDbContext.Products.AddRange(
                new Product { Name = "Red Block", Color = BlockColor.Red, Outline = "2x2 block", OrderBinId = "ORD_RED", ResortBinId = "RES_RED" },
                new Product { Name = "Green Block", Color = BlockColor.Green, Outline = "2x2 block", OrderBinId = "ORD_GREEN", ResortBinId = "RES_GREEN" },
                new Product { Name = "Blue Block", Color = BlockColor.Blue, Outline = "2x4 block", OrderBinId = "ORD_BLUE", ResortBinId = "RES_BLUE" },
                new Product { Name = "Yellow Roof", Color = BlockColor.Yellow, Outline = "Roof", OrderBinId = "ORD_YELLOW", ResortBinId = "RES_YELLOW" }
            );
            await _appDbContext.SaveChangesAsync();
        }

        if (!await _appDbContext.Orders.AnyAsync())
        {
            var customerId = await _appDbContext.Customers
                .OrderBy(c => c.Id)
                .Select(c => c.Id)
                .FirstAsync();
            var products = await _appDbContext.Products.OrderBy(p => p.Id).ToListAsync();

            var order = new Order
            {
                CustomerId = customerId,
                Status = OrderStatus.Pending,
                Lines = new List<OrderLine>
                {
                    new() { ProductId = products[0].Id, Quantity = 3 },
                    new() { ProductId = products[1].Id, Quantity = 2 },
                    new() { ProductId = products[2].Id, Quantity = 1 }
                }
            };

            _appDbContext.Orders.Add(order);
            await _appDbContext.SaveChangesAsync();
        }

        return databaseIsCreated;
    }

    private async void CreateUserButton_OnClick(object? sender, RoutedEventArgs e)
    {
        var (username, password, isAdmin) =
            (CreateUserUsername.Text, CreateUserPassword.Text, CreateUserIsAdmin.IsChecked);

        if (await _accountService.UsernameExistsAsync(username))
        {
            _log($"Username {username} exists.");
            return;
        }

        await _accountService.NewAccountAsync(username, password, (bool)isAdmin);
        _log($"Created user: {username}.");
    }

    private async void LoginButton_OnClick(object? sender, RoutedEventArgs e)
    {
        if (!await _accountService.UsernameExistsAsync(LoginUsername.Text))
        {
            _log("Username does not exist.");
            return;
        }

        if (!await _accountService.CredentialsCorrectAsync(LoginUsername.Text, LoginPassword.Text))
        {
            _log("Password wrong.\n");
            return;
        }

        var account = await _accountService.GetAccountAsync(LoginUsername.Text);
        _currentAccount = account;
        LogoutButton.IsVisible = true;

        LoginTab.IsVisible = false;
        RobotTab.IsVisible = true;
        OrdersTab.IsVisible = true;
        CustomersTab.IsVisible = true;

        if (account.IsAdmin)
        {
            UsersTab.IsVisible = true;
            CustomersTab.IsVisible = true;
            if (_customerCreatePanel != null) _customerCreatePanel.IsVisible = true;
            UsersTab.IsSelected = true;
        }
        else
        {
            if (_customerCreatePanel != null) _customerCreatePanel.IsVisible = false;
            RobotTab.IsSelected = true;
        }

        _log($"{account.Username} logged in.");
        LoginUsername.Text = "";
        LoginPassword.Text = "";

        await LoadCustomersAsync();
        await LoadOrdersAsync();
    }

    private async void LogoutButton_OnClick(object? sender, RoutedEventArgs e)
    {
        foreach (TabItem item in TabControl.Items)
            item.IsVisible = false;
        LoginTab.IsVisible = true;
        LoginTab.IsSelected = true;
        LogoutButton.IsVisible = false;
        _currentAccount = null;
        _log("Logged out.");
    }

    private void ClearLogButton_OnClick(object? sender, RoutedEventArgs e)
    {
        LogOutput.Text = "";
    }

    private void InitializeCustomerControls()
    {
        if (_customersGrid != null)
            _customersGrid.ItemsSource = _customers;

        if (_ordersGrid != null)
            _ordersGrid.ItemsSource = _orders;

        if (_orderCustomerComboBox != null)
            _orderCustomerComboBox.ItemsSource = _customers;

        if (_customerCreatePanel != null)
            _customerCreatePanel.IsVisible = false;
    }

    private async Task LoadCustomersAsync()
    {
        if (_customerService == null)
            return;

        var customers = await _customerService.GetCustomersAsync();
        _customers.Clear();
        foreach (var customer in customers)
            _customers.Add(customer);

        if (_orderCustomerComboBox != null && _orderCustomerComboBox.SelectedItem == null && _customers.Count > 0)
            _orderCustomerComboBox.SelectedIndex = 0;
    }

    private async Task LoadOrdersAsync()
    {
        if (_orderService == null)
            return;

        var selectedId = _selectedOrder?.Id;
        var orders = await _orderService.GetOrdersAsync();
        _orders.Clear();

        foreach (var order in orders)
        {
            var items = order.Lines
                .Select(line => new SortingOrderItem(
                    line.ProductId,
                    line.Product.Name,
                    line.Product.Color,
                    line.Quantity))
                .ToList();

            _orders.Add(new OrderViewModel
            {
                Id = order.Id,
                CustomerName = order.Customer.Name,
                Status = order.Status,
                ItemsSummary = string.Join(", ", items.Select(i => $"{i.Quantity}x {i.ProductName}")),
                SortingOrder = new SortingOrder(order.Id, order.Customer.Name, items)
            });
        }

        if (_ordersGrid != null && selectedId.HasValue)
        {
            var match = _orders.FirstOrDefault(o => o.Id == selectedId.Value);
            if (match != null)
                _ordersGrid.SelectedItem = match;
        }

        UpdateOrderSelection();
    }

    private void UpdateOrderSelection()
    {
        _selectedOrder = _ordersGrid?.SelectedItem as OrderViewModel;
        var enable = _selectedOrder?.Status == OrderStatus.Pending;
        if (_sortOrderButton != null)
            _sortOrderButton.IsEnabled = enable == true;
    }

    private async Task SortSelectedOrderAsync()
    {
        if (_selectedOrder == null)
        {
            UiLog("[Orders] Select an order to sort.");
            return;
        }

        await SendOrderToRobotAsync(_selectedOrder.Id);
    }

    private async Task CreateAndSortOrderAsync()
    {
        if (_orderService == null)
            return;

        if (_orderCustomerComboBox?.SelectedItem is not Customer customer)
        {
            UiLog("[Orders] Select a customer for the order.");
            return;
        }

        var quantities = new Dictionary<BlockColor, int>
        {
            [BlockColor.Red] = ParseQuantity(_redQuantityTextBox),
            [BlockColor.Green] = ParseQuantity(_greenQuantityTextBox),
            [BlockColor.Blue] = ParseQuantity(_blueQuantityTextBox),
            [BlockColor.Yellow] = ParseQuantity(_yellowQuantityTextBox)
        };

        if (quantities.Values.All(q => q <= 0))
        {
            UiLog("[Orders] Specify at least one block to sort.");
            return;
        }

        try
        {
            var orderId = await _orderService.CreateOrderAsync(customer.Id, quantities);
            UiLog($"[Orders] Created order #{orderId} for {customer.Name}.");
            ResetOrderForm();
            await SendOrderToRobotAsync(orderId);
        }
        catch (Exception ex)
        {
            UiLog("[Orders] Create error: " + ex.Message);
        }
    }

    private async Task SendOrderToRobotAsync(int orderId)
    {
        if (_orderService == null)
            return;

        if (_robotConnection == null || !_robotConnection.Connected)
        {
            UiLog("[Orders] Connect to the robot before sorting.");
            return;
        }

        try
        {
            await _orderService.UpdateStatusAsync(orderId, OrderStatus.Processing);
            var orderEntity = await _orderService.GetOrderDetailsAsync(orderId);
            var sortingOrder = BuildSortingOrder(orderEntity);
            var options = SorterColorOptions.FromOrder(sortingOrder) with
            {
                OrderDropPoseOverride = "p[-0.206331968965, -0.497838673522, -0.064026522761, -2.613660637500, 1.335120535459, -0.025721254140]",
                ResortDropPoseOverride = "p[-0.206331968965, -0.197838673522, -0.064026522761, -2.613660637500, 1.335120535459, -0.025721254140]"
            };
            var script = SorterColorScriptBuilder.Build(options);
            await Task.Run(() => _robotConnection.SendUrscript(script));
            UiLog($"[Orders] Script sent for order #{orderId}.");
            await _orderService.UpdateStatusAsync(orderId, OrderStatus.Completed);
        }
        catch (Exception ex)
        {
            UiLog("[Orders] Sorting error: " + ex.Message);
            await _orderService.UpdateStatusAsync(orderId, OrderStatus.Pending);
        }
        finally
        {
            await LoadOrdersAsync();
        }
    }

    private static SortingOrder BuildSortingOrder(Order orderEntity)
    {
        var items = orderEntity.Lines
            .Select(line => new SortingOrderItem(
                line.ProductId,
                line.Product.Name,
                line.Product.Color,
                line.Quantity))
            .ToList();

        return new SortingOrder(orderEntity.Id, orderEntity.Customer.Name, items);
    }

    private static int ParseQuantity(TextBox? textBox)
    {
        if (textBox == null)
            return 0;

        return int.TryParse(textBox.Text, out var value) && value > 0 ? value : 0;
    }

    private void ResetOrderForm()
    {
        if (_redQuantityTextBox != null) _redQuantityTextBox.Text = "0";
        if (_greenQuantityTextBox != null) _greenQuantityTextBox.Text = "0";
        if (_blueQuantityTextBox != null) _blueQuantityTextBox.Text = "0";
        if (_yellowQuantityTextBox != null) _yellowQuantityTextBox.Text = "0";
    }

    private async Task CreateCustomerAsync()
    {
        if (_customerService == null)
            return;

        if (_currentAccount == null)
        {
            UiLog("[Customers] You need to login before creating customers.");
            return;
        }

        var name = _customerNameTextBox?.Text?.Trim() ?? string.Empty;
        var address = _customerAddressTextBox?.Text?.Trim() ?? string.Empty;

        if (string.IsNullOrWhiteSpace(name))
        {
            UiLog("[Customers] Name is required.");
            return;
        }

        if (name.Length > 20)
        {
            UiLog("[Customers] Name must be 20 characters or fewer.");
            return;
        }

        if (string.IsNullOrWhiteSpace(address))
        {
            UiLog("[Customers] Address is required.");
            return;
        }

        if (address.Length > 30)
        {
            UiLog("[Customers] Address must be 30 characters or fewer.");
            return;
        }

        try
        {
            await _customerService.CreateCustomerAsync(_currentAccount.Id, name, address);
            UiLog($"[Customers] Created '{name}'.");
            await LoadCustomersAsync();

            if (_customerNameTextBox != null) _customerNameTextBox.Text = "";
            if (_customerAddressTextBox != null) _customerAddressTextBox.Text = "";
        }
        catch (Exception ex)
        {
            var detail = ex.InnerException?.Message ?? ex.Message;
            UiLog("[Customers] Create error: " + detail);
        }
    }

    public sealed class OrderViewModel
    {
        public int Id { get; init; }
        public string CustomerName { get; init; } = string.Empty;
        public OrderStatus Status { get; set; }
        public string ItemsSummary { get; init; } = string.Empty;
        public SortingOrder SortingOrder { get; init; } =
            new SortingOrder(0, string.Empty, Array.Empty<SortingOrderItem>());
    }
}
