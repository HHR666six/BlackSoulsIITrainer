namespace BlackSoulsTrainer;

internal sealed class MainForm : Form
{
    private static readonly Color CanvasColor = Color.FromArgb(242, 239, 235);
    private static readonly Color TextColor = Color.FromArgb(39, 33, 38);
    private static readonly Color MutedColor = Color.FromArgb(101, 88, 97);
    private static readonly Color AccentColor = Color.FromArgb(119, 49, 66);
    private static readonly Color AlternateRowColor = Color.FromArgb(249, 246, 245);
    private static readonly string[] ParameterNames = ["攻击力", "防御力", "魔力", "魔法防御", "速度", "运"];

    private readonly string _gameDirectory;
    private readonly Font _sectionFont;
    private readonly System.Windows.Forms.Timer _timer = new() { Interval = 100 };
    private GameMemory? _memory;
    private LiveActorReader? _actors;
    private LivePartyEditor? _party;
    private LiveActorReader.Snapshot? _current;
    private List<LivePartyEditor.ItemStack> _inventory = [];
    private List<LivePartyEditor.CatalogItem>? _catalog;
    private InventoryGame? _inventoryGame;
    private bool _startingInventoryGame;
    private long _nextRefresh;

    private readonly TabControl _tabs = new() { Dock = DockStyle.Fill, Margin = Padding.Empty };
    private readonly Button _connect = Button("连接游戏");
    private readonly Label _status = Value("未连接");
    private readonly Label _name = Value();
    private readonly Label _level = Value();
    private readonly Label _experience = Value();
    private readonly Label _hp = Value();
    private readonly Label _mp = Value();
    private readonly Label[] _parameters = ParameterNames.Select(_ => Value()).ToArray();
    private readonly NumericUpDown[] _parameterTargets = ParameterNames.Select(_ => Number(int.MaxValue, int.MinValue)).ToArray();
    private readonly Button[] _writeParameters = ParameterNames.Select(_ => Button("修改")).ToArray();
    private readonly Label _parameterStatus = Caption("");
    private readonly Label[] _combatRates = ActorStats.CombatRates.Select(_ => Value()).ToArray();
    private readonly Label _sen = Value();
    private readonly Label _souls = Value();
    private readonly Label _inventoryStatus = Caption("进入游戏后读取背包");
    private readonly Label _catalogStatus = Caption("从此页启动游戏后可添加道具");
    private readonly CheckBox _lockHp = new() { Text = "锁定 HP", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly CheckBox _lockMp = new() { Text = "锁定 MP", AutoSize = true, Anchor = AnchorStyles.Left };
    private readonly NumericUpDown _hpTarget = Number(1_073_741_823);
    private readonly NumericUpDown _mpTarget = Number(1_073_741_823);
    private readonly NumericUpDown _senTarget = new()
    {
        Minimum = LivePartyEditor.MinSen, Maximum = LivePartyEditor.MaxSen, Width = 116,
        ThousandsSeparator = true, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left
    };
    private readonly NumericUpDown _soulTarget = Number(LivePartyEditor.MaxSouls);
    private readonly NumericUpDown _itemTarget = Number(LivePartyEditor.MaxQuantity, 1);
    private readonly NumericUpDown _addTarget = Number(LivePartyEditor.MaxQuantity, 1);
    private readonly Button _writeSouls = Button("修改灵魂");
    private readonly Button _writeSen = Button("修改 SEN");
    private readonly Button _writeItem = Button("修改数量");
    private readonly Button _addItem = Button("添加到背包");
    private readonly Button _startInventoryGame = Button("启动游戏");
    private readonly ComboBox _category = new()
    {
        DropDownStyle = ComboBoxStyle.DropDownList, Width = 94, Anchor = AnchorStyles.Left
    };
    private readonly TextBox _search = new() { PlaceholderText = "搜索名称或 ID", Dock = DockStyle.Fill };
    private readonly ListView _items = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false,
        Dock = DockStyle.Fill
    };
    private readonly ListView _availableItems = new()
    {
        View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, Dock = DockStyle.Fill
    };

    internal MainForm(string gameDirectory)
    {
        _gameDirectory = gameDirectory;
        Text = "BLACK SOULS II 修改器";
        StartPosition = FormStartPosition.CenterScreen;
        AutoScaleMode = AutoScaleMode.Dpi;
        Font = new Font("Microsoft YaHei UI", 9);
        _sectionFont = new Font(Font.FontFamily, 11, FontStyle.Bold);
        BackColor = CanvasColor;
        ForeColor = TextColor;
        SuspendLayout();
        ClientSize = new Size(820, 715);
        BuildLayout();
        AutoScaleDimensions = new SizeF(96, 96);
        ResumeLayout(true);
        MinimumSize = SizeFromClientSize(new Size(LogicalToDeviceUnits(760), LogicalToDeviceUnits(665)));
        UpdateControls();

        _connect.Click += (_, _) => Connect();
        _timer.Tick += (_, _) => Tick();
        _writeSouls.Click += (_, _) => WriteSouls();
        _writeSen.Click += (_, _) => WriteSen();
        _writeItem.Click += (_, _) => WriteItem();
        _items.SelectedIndexChanged += (_, _) => UpdateControls();
        _availableItems.SelectedIndexChanged += (_, _) => UpdateControls();
        _category.SelectedIndexChanged += (_, _) => FilterCatalog();
        _search.TextChanged += (_, _) => FilterCatalog();
        _addItem.Click += (_, _) => AddItem();
        _startInventoryGame.Click += async (_, _) => await StartInventoryGame();
        _tabs.SelectedIndexChanged += (_, _) => RefreshGame();
        Disposed += (_, _) => _sectionFont.Dispose();
        FormClosed += (_, _) =>
        {
            _timer.Dispose();
            _memory?.Dispose();
        };
        FormClosing += (_, e) => e.Cancel |= _startingInventoryGame;
    }

    private void BuildLayout()
    {
        var root = Grid(1, 2, stretchRow: 1);
        root.Controls.Add(BuildHeader(), 0, 0);

        var body = Grid(2, 3);
        body.Padding = new Padding(12);
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 41));
        body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 59));
        body.Controls.Add(Section("角色概况", BuildCharacter()), 0, 0);
        body.Controls.Add(Section("生命与魔力", BuildVitals()), 1, 0);
        body.Controls.Add(Section("基础属性", BuildParameters()), 0, 1);
        body.Controls.Add(Section("战斗属性", BuildCombatRates()), 1, 1);

        var resources = Grid(2, 1);
        resources.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        resources.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        resources.Controls.Add(BuildResource("SEN", _sen, _senTarget, _writeSen), 0, 0);
        resources.Controls.Add(BuildResource("灵魂", _souls, _soulTarget, _writeSouls), 1, 0);
        var resourceSection = Section("SEN 与灵魂", resources);
        body.Controls.Add(resourceSection, 0, 2);
        body.SetColumnSpan(resourceSection, 2);

        var characterPage = new TabPage("角色") { BackColor = CanvasColor };
        var inventoryPage = new TabPage("背包") { BackColor = CanvasColor };
        characterPage.Controls.Add(body);
        var inventories = Grid(2, 1, stretchRow: 0);
        inventories.Padding = new Padding(8);
        inventories.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 47));
        inventories.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 53));
        inventories.Controls.Add(BuildInventory(), 0, 0);
        inventories.Controls.Add(BuildCatalog(), 1, 0);
        inventoryPage.Controls.Add(inventories);
        _tabs.TabPages.Add(characterPage);
        _tabs.TabPages.Add(inventoryPage);
        root.Controls.Add(_tabs, 0, 1);
        Controls.Add(root);
    }

    private Control BuildHeader()
    {
        var header = Grid(2, 2);
        header.BackColor = Color.FromArgb(41, 33, 42);
        header.Padding = new Padding(16, 8, 16, 8);
        header.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        header.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

        var title = Value("BLACK SOULS II");
        var titleFont = new Font(Font.FontFamily, 16, FontStyle.Bold);
        title.Font = titleFont;
        title.Disposed += (_, _) => titleFont.Dispose();
        title.ForeColor = Color.White;
        title.Margin = new Padding(0, 0, 0, 2);
        _status.ForeColor = Color.FromArgb(231, 214, 222);
        _status.Margin = Padding.Empty;
        _connect.BackColor = AccentColor;
        _connect.ForeColor = Color.White;
        _connect.FlatAppearance.BorderSize = 0;
        _connect.FlatAppearance.MouseOverBackColor = Color.FromArgb(140, 59, 79);
        _connect.FlatAppearance.MouseDownBackColor = Color.FromArgb(96, 38, 51);
        _connect.Size = new Size(96, 34);
        _connect.Anchor = AnchorStyles.Right;
        header.Controls.Add(title, 0, 0);
        header.Controls.Add(_status, 0, 1);
        header.Controls.Add(_connect, 1, 0);
        header.SetRowSpan(_connect, 2);
        return header;
    }

    private Control BuildCharacter()
    {
        var character = Grid(2, 3);
        character.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        character.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _name.AutoSize = false;
        _name.AutoEllipsis = true;
        _name.Dock = DockStyle.Fill;
        _name.Height = 22;
        _name.TextAlign = ContentAlignment.MiddleLeft;
        _name.Font = _sectionFont;
        _name.AccessibleName = "角色名称";
        _level.AccessibleName = "等级";
        character.Controls.Add(_name, 0, 0);
        character.Controls.Add(_level, 1, 0);
        var experienceCaption = Caption("经验");
        character.Controls.Add(experienceCaption, 0, 1);
        character.SetColumnSpan(experienceCaption, 2);
        _experience.Margin = new Padding(0, 0, 4, 2);
        _experience.AccessibleName = "经验";
        character.Controls.Add(_experience, 0, 2);
        character.SetColumnSpan(_experience, 2);
        character.ClientSizeChanged += (_, _) =>
            _experience.MaximumSize = new Size(Math.Max(1, character.ClientSize.Width - _experience.Margin.Horizontal), 0);
        return character;
    }

    private Control BuildVitals()
    {
        var vitals = Grid(4, 3);
        vitals.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        vitals.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        vitals.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        vitals.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        vitals.Controls.Add(Caption("当前 / 上限"), 1, 0);
        vitals.Controls.Add(Caption("锁定值"), 2, 0);

        _hpTarget.AccessibleName = "HP 锁定值";
        _mpTarget.AccessibleName = "MP 锁定值";
        vitals.Controls.Add(Caption("HP"), 0, 1);
        vitals.Controls.Add(_hp, 1, 1);
        vitals.Controls.Add(_hpTarget, 2, 1);
        vitals.Controls.Add(_lockHp, 3, 1);
        vitals.Controls.Add(Caption("MP"), 0, 2);
        vitals.Controls.Add(_mp, 1, 2);
        vitals.Controls.Add(_mpTarget, 2, 2);
        vitals.Controls.Add(_lockMp, 3, 2);
        return vitals;
    }

    private Control BuildParameters()
    {
        var stats = Grid(4, ParameterNames.Length + 2);
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stats.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        stats.Controls.Add(Caption("当前值"), 1, 0);
        stats.Controls.Add(Caption("目标值"), 2, 0);
        for (int i = 0; i < ParameterNames.Length; i++)
        {
            int slot = i;
            string name = ParameterNames[i];
            var current = _parameters[i];
            var target = _parameterTargets[i];
            var write = _writeParameters[i];
            current.AccessibleName = $"{name} 当前值";
            target.AccessibleName = $"{name} 目标值";
            target.Value = 0;
            target.Width = 104;
            write.AccessibleName = $"修改{name}";
            write.Size = new Size(52, 25);
            write.Margin = new Padding(2, 1, 0, 1);
            write.Click += (_, _) => WriteParameter(slot);
            stats.Controls.Add(Caption(name), 0, i + 1);
            stats.Controls.Add(current, 1, i + 1);
            stats.Controls.Add(target, 2, i + 1);
            stats.Controls.Add(write, 3, i + 1);
        }
        _parameterStatus.AutoSize = false;
        _parameterStatus.Dock = DockStyle.Top;
        _parameterStatus.Height = 18;
        _parameterStatus.AutoEllipsis = true;
        stats.Controls.Add(_parameterStatus, 0, ParameterNames.Length + 1);
        stats.SetColumnSpan(_parameterStatus, 4);
        return stats;
    }

    private Control BuildCombatRates()
    {
        var combat = Grid(3, 3);
        for (int column = 0; column < combat.ColumnCount; column++)
            combat.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100f / combat.ColumnCount));

        // Keep hit, critical and counter together, then avoidance and defense, then HP/MP effects.
        int[] order = [0, 1, 5, 2, 3, 6, 4, 7, 8];
        for (int i = 0; i < order.Length; i++)
        {
            int index = order[i];
            combat.Controls.Add(Metric(ActorStats.CombatRates[index].Name, _combatRates[index]), i % 3, i / 3);
        }
        return combat;
    }

    private static Control Metric(string name, Label value)
    {
        var metric = Grid(2, 1);
        metric.Margin = new Padding(0, 0, 12, 0);
        metric.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        metric.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        metric.Controls.Add(Caption(name), 0, 0);
        value.Anchor = AnchorStyles.Right;
        value.AccessibleName = name;
        metric.Controls.Add(value, 1, 0);
        return metric;
    }

    private static Control BuildResource(string name, Label current, NumericUpDown target, Button write)
    {
        var resource = Grid(4, 1);
        resource.Margin = new Padding(0, 0, 8, 0);
        resource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        resource.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        resource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        resource.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        target.AccessibleName = $"{name} 目标值";
        resource.Controls.Add(Caption(name), 0, 0);
        resource.Controls.Add(current, 1, 0);
        resource.Controls.Add(target, 2, 0);
        resource.Controls.Add(write, 3, 0);
        return resource;
    }

    private Control BuildInventory()
    {
        var inventory = Grid(1, 3, stretchRow: 0);

        _items.Margin = new Padding(0, 0, 0, 6);
        _items.BorderStyle = BorderStyle.FixedSingle;
        _items.ForeColor = TextColor;
        _items.AccessibleName = "背包物品";
        var kind = _items.Columns.Add("类别", LogicalToDeviceUnits(68));
        var name = _items.Columns.Add("名称", LogicalToDeviceUnits(350));
        var quantity = _items.Columns.Add("数量", LogicalToDeviceUnits(52), HorizontalAlignment.Right);
        var id = _items.Columns.Add("ID", LogicalToDeviceUnits(44), HorizontalAlignment.Right);
        _items.ClientSizeChanged += (_, _) =>
        {
            int reserved = kind.Width + quantity.Width + id.Width + SystemInformation.VerticalScrollBarWidth;
            name.Width = Math.Max(LogicalToDeviceUnits(120), _items.ClientSize.Width - reserved);
        };
        inventory.Controls.Add(_items, 0, 0);

        var toolbar = Grid(4, 1);
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        toolbar.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        var refresh = Button("刷新背包");
        refresh.Click += (_, _) => RefreshGame();
        _itemTarget.AccessibleName = "背包目标数量";
        _inventoryStatus.Margin = new Padding(0, 4, 0, 0);
        toolbar.Controls.Add(Caption("目标数量"), 0, 0);
        toolbar.Controls.Add(_itemTarget, 1, 0);
        toolbar.Controls.Add(_writeItem, 2, 0);
        toolbar.Controls.Add(refresh, 3, 0);
        inventory.Controls.Add(toolbar, 0, 1);
        inventory.Controls.Add(_inventoryStatus, 0, 2);
        return Section("已持有物品", inventory, fill: true);
    }

    private Control BuildCatalog()
    {
        var catalog = Grid(1, 4, stretchRow: 1);
        var filters = Grid(2, 1);
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        filters.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        _category.AccessibleName = "道具类别";
        _category.Items.AddRange(Enum.GetValues<LivePartyEditor.Category>()
            .Select(category => (object)LivePartyEditor.CategoryName(category)).ToArray());
        _category.SelectedIndex = 0;
        _search.AccessibleName = "搜索道具名称或 ID";
        filters.Controls.Add(_category, 0, 0);
        filters.Controls.Add(_search, 1, 0);
        catalog.Controls.Add(filters, 0, 0);

        _availableItems.AccessibleName = "可添加道具";
        _availableItems.BorderStyle = BorderStyle.FixedSingle;
        _availableItems.Margin = new Padding(0, 6, 0, 6);
        var name = _availableItems.Columns.Add("名称", LogicalToDeviceUnits(200));
        var id = _availableItems.Columns.Add("ID", LogicalToDeviceUnits(46), HorizontalAlignment.Right);
        var limit = _availableItems.Columns.Add("上限", LogicalToDeviceUnits(54), HorizontalAlignment.Right);
        _availableItems.ClientSizeChanged += (_, _) =>
            name.Width = Math.Max(LogicalToDeviceUnits(80), _availableItems.ClientSize.Width -
                id.Width - limit.Width - SystemInformation.VerticalScrollBarWidth);
        catalog.Controls.Add(_availableItems, 0, 1);

        var actions = Grid(4, 1);
        for (int i = 0; i < actions.ColumnCount; i++)
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        _addTarget.AccessibleName = "添加数量";
        _addItem.Width = 94;
        actions.Controls.Add(Caption("添加数量"), 0, 0);
        actions.Controls.Add(_addTarget, 1, 0);
        actions.Controls.Add(_addItem, 2, 0);
        actions.Controls.Add(_startInventoryGame, 3, 0);
        catalog.Controls.Add(actions, 0, 2);
        _catalogStatus.AutoEllipsis = true;
        _catalogStatus.AutoSize = false;
        _catalogStatus.Dock = DockStyle.Top;
        _catalogStatus.Height = 22;
        catalog.Controls.Add(_catalogStatus, 0, 3);
        return Section("添加道具", catalog, fill: true);
    }

    private TableLayoutPanel Section(string title, Control content, bool fill = false)
    {
        var section = Grid(1, 2, stretchRow: fill ? 1 : -1);
        section.BackColor = Color.White;
        section.Margin = new Padding(4);
        section.Padding = new Padding(11, 6, 11, 6);
        var heading = Value(title);
        heading.Font = _sectionFont;
        heading.ForeColor = AccentColor;
        heading.Margin = new Padding(0, 0, 0, 3);
        section.Controls.Add(heading, 0, 0);
        section.Controls.Add(content, 0, 1);
        section.ClientSizeChanged += (_, _) =>
            content.MaximumSize = new Size(Math.Max(1, section.ClientSize.Width - section.Padding.Horizontal), 0);
        return section;
    }

    private static TableLayoutPanel Grid(int columns, int rows, int stretchRow = -1)
    {
        var grid = new TableLayoutPanel
        {
            ColumnCount = columns, RowCount = rows, Dock = DockStyle.Fill, Margin = Padding.Empty,
            AutoSize = stretchRow < 0, AutoSizeMode = AutoSizeMode.GrowAndShrink
        };
        for (int row = 0; row < rows; row++)
            grid.RowStyles.Add(row == stretchRow
                ? new RowStyle(SizeType.Percent, 100)
                : new RowStyle(SizeType.AutoSize));
        return grid;
    }

    private static Label Value(string text = "—") => new()
        { Text = text, AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 4, 2) };
    private static Label Caption(string text) => new()
        { Text = text, AutoSize = true, ForeColor = MutedColor, Anchor = AnchorStyles.Left, Margin = new Padding(0, 2, 6, 2) };
    private static Button Button(string text) => new()
    {
        Text = text, Size = new Size(80, 28), FlatStyle = FlatStyle.Flat,
        BackColor = AlternateRowColor, ForeColor = AccentColor, Anchor = AnchorStyles.Left,
        Margin = new Padding(4, 3, 0, 3)
    };
    private static NumericUpDown Number(int max, int min = 0) => new()
    {
        Minimum = min, Maximum = max, Value = min, Width = max <= 99 ? 60 : 116,
        ThousandsSeparator = true, TextAlign = HorizontalAlignment.Right, Anchor = AnchorStyles.Left
    };

    private void Connect()
    {
        Disconnect();
        TryConnect();
        _timer.Start();
    }

    private void TryConnect()
    {
        _nextRefresh = Environment.TickCount64 + 1000;
        var directory = _inventoryGame is { IsRunning: true } launched ? launched.DirectoryPath : _gameDirectory;
        var (memory, status) = GameMemory.Attach(directory);
        if (memory is null)
        {
            _status.Text = status;
            return;
        }
        _memory = memory;
        var ruby = new RgssRuntime(memory, memory.ModuleBase);
        _actors = new LiveActorReader(ruby);
        _party = new LivePartyEditor(ruby, _actors);
        RefreshGame();
    }

    private void Disconnect()
    {
        _memory?.Dispose();
        _memory = null;
        _actors = null;
        _party = null;
        ClearDisplay();
        _status.Text = "等待启动 BLACK SOULS II";
    }

    private void Tick()
    {
        if (_inventoryGame is { IsRunning: false } exited)
        {
            _inventoryGame = null;
            exited.Dispose();
            Disconnect();
            _catalogStatus.Text = exited.Pending ? "游戏已退出，添加结果未确认" : "从此页启动游戏后可添加道具";
            _nextRefresh = 0;
        }
        if (_memory is { IsAlive: false }) Disconnect();
        if (_inventoryGame?.Poll() is string result)
        {
            RefreshGame();
            _catalogStatus.Text = result;
        }
        else if (_inventoryGame?.ResumeGameForPendingAdd(Handle) is string status)
        {
            _catalogStatus.Text = status;
        }
        long now = Environment.TickCount64;
        if (_memory is null)
        {
            if (now >= _nextRefresh) TryConnect();
            return;
        }
        if (now >= _nextRefresh) RefreshGame();
        if (_current is { } actor && (_lockHp.Checked || _lockMp.Checked)) ApplyLocks(actor);
    }

    private void ApplyLocks(LiveActorReader.Snapshot actor)
    {
        if (_actors?.IsCurrent(actor.Owner, actor.Health) != true)
        {
            ClearDisplay();
            _nextRefresh = 0;
            _status.Text = "已连接 · 等待重新定位角色";
            return;
        }
        if (_lockHp.Checked) _actors.WriteVital(actor, hp: true, (int)_hpTarget.Value);
        if (_lockMp.Checked) _actors.WriteVital(actor, hp: false, (int)_mpTarget.Value);
    }

    private void RefreshGame()
    {
        _nextRefresh = Environment.TickCount64 + 750;
        if (_memory is null || _actors is null || _party is null) return;
        var actor = _actors.Read();
        string connected = _memory.CanWrite ? "已连接" : "已连接（只读）";
        if (actor is null)
        {
            ClearDisplay();
            _status.Text = $"{connected} · 等待开始新游戏或载入存档";
            return;
        }

        bool inventoryVisible = _tabs.SelectedIndex == 1;
        var inventory = inventoryVisible ? _party.ReadInventory(actor.Owner) : null;
        int? souls = _party.ReadSouls(actor.Owner);
        int? sen = _party.ReadSen();
        if (!_actors.IsCurrent(actor.Owner, actor.Health))
        {
            ClearDisplay();
            _nextRefresh = 0;
            _status.Text = $"{connected} · 等待重新定位角色";
            return;
        }
        if (_current?.Owner != actor.Owner || _current.Health.HpAddress != actor.Health.HpAddress ||
            _current.Health.MpAddress != actor.Health.MpAddress)
        {
            ClearDisplay();
            _hpTarget.Value = actor.Health.Hp;
            _mpTarget.Value = actor.Health.Mp;
            _soulTarget.Value = Math.Clamp(souls ?? 0, 0, LivePartyEditor.MaxSouls);
        }
        var previousParameters = _current?.Parameters;
        _current = actor;
        _status.Text = actor.SaveSlot is int slot ? $"{connected} · 存档 {slot:D2}" : $"{connected} · 当前游戏";
        _name.Text = string.IsNullOrWhiteSpace(actor.Name) ? $"角色 #{actor.Owner.ActorId}" : actor.Name;
        _level.Text = $"Lv {actor.Level}";
        _experience.Text = FormatExperience(actor);
        _hp.Text = FormatHealth(actor.Health.Hp, actor.Parameters?[ActorStats.Mhp]);
        _mp.Text = FormatHealth(actor.Health.Mp, actor.Parameters?[ActorStats.Mmp]);
        for (int i = 0; i < _parameters.Length; i++)
        {
            int index = i + ActorStats.Atk;
            int? stat = actor.Parameters?[index];
            var target = _parameterTargets[i];
            if (stat is int current && (previousParameters is null ||
                (!target.ContainsFocus && target.Value == previousParameters[index])))
                target.Value = current;
            _parameters[i].Text = stat?.ToString("N0") ?? "—";
        }
        for (int i = 0; i < _combatRates.Length; i++)
            _combatRates[i].Text = actor.CombatRates?[i] is double rate && double.IsFinite(rate * 100)
                ? $"{Math.Truncate(rate * 100):0}%" : "—";
        if (sen is int value && (_sen.Text == "—" ||
            (!_senTarget.Focused && _senTarget.Value.ToString("N0") == _sen.Text)))
            _senTarget.Value = value;
        _sen.Text = sen?.ToString("N0") ?? "—";
        _souls.Text = souls?.ToString("N0") ?? "—";
        if (inventory is not null)
        {
            RenderInventory(inventory);
            var catalog = _party.ReadCatalog(actor.Owner);
            if (!ReferenceEquals(_catalog, catalog))
            {
                _catalog = catalog;
                FilterCatalog();
            }
        }
        UpdateControls();
    }

    private static string FormatHealth(int value, int? max) => max is int limit ? $"{value:N0} / {limit:N0}" : $"{value:N0}";

    private static string FormatExperience(LiveActorReader.Snapshot actor)
    {
        if (actor.Experience is not int exp) return "—";
        if (actor.AtMaxLevel) return $"{exp:N0}（已满级）";
        return actor.NextLevelExperience is long next
            ? $"{exp:N0} / {next:N0}（还需 {Math.Max(0, next - exp):N0}）"
            : $"{exp:N0}";
    }

    private LivePartyEditor.ItemKey? SelectedItem
        => _items.SelectedItems.Count == 1 && _items.SelectedItems[0].Tag is LivePartyEditor.ItemKey key ? key : null;

    private void RenderInventory(List<LivePartyEditor.ItemStack> items)
    {
        _inventoryStatus.Text = items.Count == 0 ? "背包为空" : $"共 {items.Count} 种";
        if (_inventory.SequenceEqual(items)) return;
        var selected = SelectedItem;
        _inventory = items;
        _items.BeginUpdate();
        try
        {
            _items.Items.Clear();
            foreach (var entry in items)
            {
                var row = new ListViewItem([LivePartyEditor.KindName(entry.Key.Kind), entry.Name,
                    entry.Quantity.ToString(), entry.Key.Id.ToString()])
                {
                    Tag = entry.Key,
                    BackColor = _items.Items.Count % 2 == 0 ? _items.BackColor : AlternateRowColor
                };
                _items.Items.Add(row);
                row.Selected = entry.Key == selected;
            }
        }
        finally { _items.EndUpdate(); }
    }

    private LivePartyEditor.CatalogItem? SelectedCatalogItem
        => _availableItems.SelectedItems.Count == 1
            ? _availableItems.SelectedItems[0].Tag as LivePartyEditor.CatalogItem : null;

    private void FilterCatalog()
    {
        var selected = SelectedCatalogItem?.Key;
        var category = (LivePartyEditor.Category)_category.SelectedIndex;
        string query = _search.Text.Trim();
        _availableItems.BeginUpdate();
        try
        {
            _availableItems.Items.Clear();
            foreach (var entry in _catalog ?? [])
            {
                if (entry.Category != category ||
                    (!entry.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) &&
                        !entry.Key.Id.ToString().Contains(query, StringComparison.Ordinal)))
                    continue;
                var row = new ListViewItem([entry.Name, entry.Key.Id.ToString(), entry.Limit.ToString()])
                {
                    Tag = entry,
                    BackColor = _availableItems.Items.Count % 2 == 0 ? _availableItems.BackColor : AlternateRowColor
                };
                _availableItems.Items.Add(row);
                row.Selected = entry.Key == selected;
            }
        }
        finally { _availableItems.EndUpdate(); }
        UpdateControls();
    }

    private async Task StartInventoryGame()
    {
        _startingInventoryGame = true;
        _catalogStatus.Text = "正在准备游戏并启动…";
        UpdateControls();
        try
        {
            _inventoryGame = await Task.Run(() => InventoryGame.Start(_gameDirectory));
            _catalogStatus.Text = "载入存档后，可在地图或主菜单中添加道具";
            Connect();
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or
            InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            ErrorLog.Write("启动道具添加模式", exception);
            _catalogStatus.Text = exception.Message;
        }
        finally
        {
            _startingInventoryGame = false;
            UpdateControls();
        }
    }

    private void AddItem()
    {
        if (_current is not { } actor || SelectedCatalogItem is not { } item ||
            _inventoryGame is not { IsRunning: true, Pending: false } game) return;
        int quantity = (int)_addTarget.Value;
        if (_actors?.ReadIdentity() != actor.Owner)
        {
            RefreshGame();
            _catalogStatus.Text = "游戏状态已变化，请重新选择道具";
            return;
        }
        try
        {
            game.Add(actor.Owner, item, quantity);
            _catalogStatus.Text = $"正在添加 {item.Name}…";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            ErrorLog.Write("发送道具添加请求", exception);
            _catalogStatus.Text = "添加请求失败，请重试";
        }
        UpdateControls();
    }

    private void WriteSouls()
    {
        bool written = _current is { } actor && _party?.WriteSouls(actor.Owner, (int)_soulTarget.Value) == true;
        RefreshGame();
        _status.Text = written ? "灵魂已修改" : "灵魂地址已变化或当前连接只读";
    }

    private void WriteParameter(int slot)
    {
        int index = slot + ActorStats.Atk;
        int target = (int)_parameterTargets[slot].Value;
        var owner = _current?.Owner;
        int? expected = owner is { } active ? _actors?.WriteParameter(active, index, target) : null;
        RefreshGame();
        string name = ParameterNames[slot];
        if (expected is int value && _current?.Owner == owner && _current?.Parameters?[index] == value)
        {
            _parameterTargets[slot].Value = value;
            _parameterStatus.Text = value == target ? $"{name}已设为 {value:N0}" : $"{name}已调整至可达值 {value:N0}";
        }
        else
        {
            _parameterStatus.Text = $"{name}修改未确认，请查看当前值";
        }
    }

    private void WriteSen()
    {
        int target = (int)_senTarget.Value;
        var owner = _current?.Owner;
        bool written = owner is { } active && _party?.WriteSen(active, target) == true;
        RefreshGame();
        _status.Text = written && _current?.Owner == owner && _sen.Text == target.ToString("N0")
            ? "SEN 已修改" : "SEN 修改结果未确认，请查看当前值";
    }

    private void WriteItem()
    {
        bool written = _current is { } actor && SelectedItem is { } key &&
            _party?.WriteQuantity(actor.Owner, key, (int)_itemTarget.Value) == true;
        RefreshGame();
        _inventoryStatus.Text = written ? "数量已修改" : "物品已变化或当前连接只读";
    }

    private void ClearDisplay()
    {
        _current = null;
        _lockHp.Checked = _lockMp.Checked = false;
        _name.Text = _level.Text = _experience.Text = _hp.Text = _mp.Text = _sen.Text = _souls.Text = "—";
        foreach (var stat in _parameters) stat.Text = "—";
        foreach (var target in _parameterTargets) target.Value = 0;
        _parameterStatus.Text = "";
        foreach (var stat in _combatRates) stat.Text = "—";
        _inventory.Clear();
        _items.Items.Clear();
        if (_catalog is not null)
        {
            _catalog = null;
            _availableItems.Items.Clear();
        }
        _inventoryStatus.Text = "进入游戏后读取背包";
        UpdateControls();
    }

    private void UpdateControls()
    {
        bool canWrite = _current is not null && _memory?.CanWrite == true;
        bool canLock = canWrite && _current?.Parameters is not null;
        if (!canLock) _lockHp.Checked = _lockMp.Checked = false;
        _lockHp.Enabled = _lockMp.Enabled = _hpTarget.Enabled = _mpTarget.Enabled = canLock;
        for (int i = 0; i < _writeParameters.Length; i++)
            _writeParameters[i].Enabled = _parameterTargets[i].Enabled = canLock;
        _writeSouls.Enabled = _soulTarget.Enabled = canWrite && _souls.Text != "—";
        _writeSen.Enabled = _senTarget.Enabled = canWrite && _sen.Text != "—";
        var selected = SelectedItem is { } key ? _catalog?.Find(entry => entry.Key == key) : null;
        _itemTarget.Maximum = selected?.Limit ?? LivePartyEditor.MaxQuantity;
        _writeItem.Enabled = _itemTarget.Enabled = canWrite && SelectedItem is not null;
        var item = SelectedCatalogItem;
        _addTarget.Maximum = item?.Limit ?? LivePartyEditor.MaxQuantity;
        _startInventoryGame.Enabled = !_startingInventoryGame && _inventoryGame is null;
        _addItem.Enabled = _addTarget.Enabled = _current is not null && item is not null &&
            _inventoryGame is { IsRunning: true, Pending: false };
    }
}
