using BCalc.Core;
using BCalc.Services;
using Microsoft.UI;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Controls.Primitives;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;

namespace BCalc;

public sealed partial class MainWindow : Window
{
    private readonly RatesClient _client = new();
    private readonly AppSettings _settings;
    private readonly DispatcherQueueTimer _timer;

    /// <summary>Тексты текущего языка; XAML берёт их через {x:Bind S.…}.</summary>
    public Strings S { get; private set; }

    private Rates? _rates;
    private string? _lastError; // причина последней ошибки загрузки — сообщение собирается на текущем языке
    private Conversion? _lastConversion;
    private bool _loading;
    private bool _ready;   // события контролов до окончания инициализации игнорируются
    private bool _syncing; // защита от зацикливания NumberBox ⇄ Slider и от событий при программной смене направления

    public MainWindow()
    {
        // Настройки читаются до InitializeComponent: тексты в XAML уже нужны на выбранном языке
        _settings = SettingsStore.Load();
        _settings.FeeHundredths = Math.Clamp(_settings.FeeHundredths, 0, Converter.FeeMaxHundredths);
        if (!Converter.FeeSteps.Contains(_settings.FeeStep)) _settings.FeeStep = Converter.DefaultFeeStep;
        _settings.SliderMax = Converter.ClampSliderMax(_settings.SliderMax);
        if (!AppSettings.RefreshIntervals.Contains(_settings.RefreshSeconds)) _settings.RefreshSeconds = AppSettings.DefaultRefreshSeconds;
        if (!Enum.IsDefined(_settings.Direction)) _settings.Direction = Direction.RubToBtc;
        // По умолчанию русский — язык, на котором приложение было изначально; другой — по выбору в настройках
        // или в установщике (SettingsStore.ApplyInstallerLanguage)
        if (_settings.Language is not { } lang || !Enum.IsDefined(lang)) _settings.Language = AppLanguage.Ru;
        if (!Enum.IsDefined(_settings.Theme)) _settings.Theme = AppTheme.System;
        if (!Enum.IsDefined(_settings.Source)) _settings.Source = RateSource.Coinbase;
        S = Strings.For(_settings.Language!.Value);

        InitializeComponent();

        ExtendsContentIntoTitleBar = true;
        SetTitleBar(AppTitleBar);
        AppWindow.Resize(new SizeInt32(640, 960));

        // Иконка окна / панели задач и картинка в собственном заголовке
        var assets = Path.Combine(AppContext.BaseDirectory, "Assets");
        var ico = Path.Combine(assets, "ZhukBit.ico");
        if (File.Exists(ico)) AppWindow.SetIcon(ico);
        var png = Path.Combine(assets, "AppIcon.png");
        if (File.Exists(png)) TitleBarIcon.Source = new BitmapImage(new Uri(png));

        // NumberBox показывает значение с шагом 0.1 % и точкой, принимает и точку, и запятую
        FeeBox.NumberFormatter = new FeeNumberFormatter();
        SliderMaxBox.NumberFormatter = new FeeNumberFormatter { WholeNumbers = true };

        FeeModeButtons.SelectedIndex = _settings.FeeMode == FeeMode.Add ? 0 : 1;
        // Содержимое блока комиссии обрезается по высоте контейнера — так оно «уезжает» под заголовок
        FeeContentHost.SizeChanged += (_, e) =>
            FeeContentHost.Clip = new RectangleGeometry { Rect = new Windows.Foundation.Rect(0, 0, e.NewSize.Width, e.NewSize.Height) };
        SetFeeExpandedState(_settings.FeeExpanded);
        SetFeeControls(_settings.FeeHundredths);
        UpdateFeeSummary();

        // Рамка выбранной пары появляется и гаснет плавно
        foreach (var sel in new[] { SelBtcRub, SelUsdRub, SelBtcUsd })
            sel.OpacityTransition = new ScalarTransition { Duration = TimeSpan.FromMilliseconds(200) };

        // Настройки: язык, тема, источник
        UpdateLanguageItems();
        SourceRadio(_settings.Source).IsChecked = true;
        ConverterView.RenderTransform = new TranslateTransform();
        SettingsView.RenderTransform = new TranslateTransform();
        RootGrid.ActualThemeChanged += (_, _) => UpdateCaptionButtons();
        ApplyTheme();
        ApplyLanguage();
        _ready = true;

        _timer = DispatcherQueue.CreateTimer();
        _timer.Tick += async (_, _) => await RefreshRatesAsync();
        ApplyRefreshInterval();

        Closed += (_, _) =>
        {
            _timer.Stop();
            SettingsStore.Save(_settings);
        };

        _ = RefreshRatesAsync();
    }

    // ---------- Курсы ----------

    private async Task RefreshRatesAsync()
    {
        if (_loading) return;
        _loading = true;
        LoadingRing.IsActive = true;
        RefreshButton.IsEnabled = false;
        try
        {
            // Если пока шёл запрос, выбрали другой источник, ответ (или ошибка) прежнего не показывается
            while (true)
            {
                var source = _settings.Source;
                try
                {
                    var rates = await _client.GetRatesAsync(source);
                    if (source != _settings.Source) continue;
                    _rates = rates;
                    _lastError = null;
                    ErrorBar.IsOpen = false;
                    ShowRates(rates);
                    Recalculate();
                }
                catch (Exception) when (source != _settings.Source)
                {
                    continue;
                }
                catch (Exception ex)
                {
                    _lastError = ex.Message;
                    ShowError();
                }
                break;
            }
        }
        finally
        {
            _loading = false;
            LoadingRing.IsActive = false;
            RefreshButton.IsEnabled = true;
        }
    }

    private void ShowRates(Rates r)
    {
        RateBtcRub.Text = MoneyFormat.Format(r.BtcRub, Currency.Rub);
        RateUsdRub.Text = MoneyFormat.Format(r.UsdRub, Currency.Rub);
        RateBtcUsd.Text = MoneyFormat.Format(r.BtcUsd, Currency.Usd);
        UpdatedText.Text = S.Updated(r.FetchedAt.ToString("HH:mm:ss"));

        SetCopyValue(CopyBtcRub, MoneyFormat.Plain(r.BtcRub, Currency.Rub));
        SetCopyValue(CopyUsdRub, MoneyFormat.Plain(r.UsdRub, Currency.Rub));
        SetCopyValue(CopyBtcUsd, MoneyFormat.Plain(r.BtcUsd, Currency.Usd));
    }

    /// <summary>Курсов нет (запуск, смена источника): прочерки и неактивные кнопки копирования.</summary>
    private void ClearRates()
    {
        foreach (var t in new[] { RateBtcRub, RateUsdRub, RateBtcUsd }) t.Text = "—";
        foreach (var (_, copy, pair) in PairCards())
        {
            copy.Tag = null;
            copy.IsEnabled = false;
            ToolTipService.SetToolTip(copy, S.CopyRate(pair.Label()));
        }
        UpdatedText.Text = S.LoadingRates;
    }

    private void ShowError()
    {
        var source = _settings.Source.Title();
        ErrorBar.Title = S.ErrorTitle(source);
        ErrorBar.Message = $"{S.FetchError(source)}: {_lastError}";
        ErrorBar.IsOpen = true;
    }

    private (Button Card, Button Copy, CurrencyPair Pair)[] PairCards() =>
    [
        (PairBtcRub, CopyBtcRub, CurrencyPair.RubBtc),
        (PairUsdRub, CopyUsdRub, CurrencyPair.RubUsd),
        (PairBtcUsd, CopyBtcUsd, CurrencyPair.UsdBtc),
    ];

    private async void RefreshButton_Click(object sender, RoutedEventArgs e) => await RefreshRatesAsync();

    // ---------- Пара, направление и сумма ----------

    /// <summary>
    /// Нажатие на карточку курса: конвертер переключается на эту пару.
    /// Ориентация сохраняется (RUB → BTC при выборе USD/BTC станет USD → BTC), а введённая сумма
    /// пересчитывается в новую исходную валюту — на экране остаются «те же деньги».
    /// </summary>
    private void PairButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string tag } || !Enum.TryParse<CurrencyPair>(tag, out var pair)) return;
        var old = _settings.Direction;
        if (pair == old.Pair()) return;

        var direction = pair.GetDirection(old.FromQuote());
        var amount = Converter.ParseAmount(AmountBox.Text);
        _settings.Direction = direction;
        UpdateDirectionUi();
        if (amount is { } a && _rates is not null && direction.From() != old.From())
            AmountBox.Text = FormatInput(Converter.Exchange(a, old.From(), direction.From(), _rates));
        Recalculate();
    }

    private void DirectionRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || _syncing) return;
        var direction = _settings.Direction.Pair().GetDirection(fromQuote: ReferenceEquals(sender, DirForwardRadio));
        if (direction == _settings.Direction) return;

        // Как на Coinbase: при смене направления подставляем полученную сумму
        var carried = _lastConversion?.WithoutFee;
        _settings.Direction = direction;
        UpdateDirectionUi();
        if (carried is { } value)
            AmountBox.Text = FormatInput(value);
        Recalculate();
    }

    // Отметка ставится сразу, пересчёт делает DirectionRadio_Checked
    private void SwapButton_Click(object sender, RoutedEventArgs e) =>
        (_settings.Direction.FromQuote() ? DirBackwardRadio : DirForwardRadio).IsChecked = true;

    /// <summary>Подсветка выбранной пары, подписи направлений и заголовок поля суммы.</summary>
    private void UpdateDirectionUi()
    {
        var direction = _settings.Direction;
        var pair = direction.Pair();
        SelBtcRub.Opacity = pair == CurrencyPair.RubBtc ? 1 : 0;
        SelUsdRub.Opacity = pair == CurrencyPair.RubUsd ? 1 : 0;
        SelBtcUsd.Opacity = pair == CurrencyPair.UsdBtc ? 1 : 0;

        _syncing = true;
        try
        {
            // Переключатели не пересоздаются: меняются только подписи и отметка
            string Label(Direction d) => $"{d.From().Code} → {d.To().Code}";
            DirForwardRadio.Content = Label(pair.GetDirection(true));
            DirBackwardRadio.Content = Label(pair.GetDirection(false));
            (direction.FromQuote() ? DirForwardRadio : DirBackwardRadio).IsChecked = true;
        }
        finally
        {
            _syncing = false;
        }

        AmountBox.Header = S.Amount(direction.From().Symbol);
    }

    private static string FormatInput(decimal value) =>
        value.ToString("0.########", System.Globalization.CultureInfo.InvariantCulture);

    private void AmountBox_TextChanged(object sender, TextChangedEventArgs e)
    {
        if (_ready) Recalculate();
    }

    // ---------- Комиссия ----------

    private void FeeBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _syncing) return;
        var value = Converter.PercentToHundredths(double.IsNaN(args.NewValue) ? 0 : (decimal)args.NewValue);
        var old = _settings.FeeHundredths;
        var step = _settings.FeeStep;
        // Стрелки NumberBox (и ↑/↓) прибавляют ровно SmallChange — как на Android, ведём к кратному шагу:
        // 1.55 % при шаге 1 %: «+» → 2 %, а не 2.55 %. Ввод с клавиатуры принимается как есть, с точностью 0.01 %.
        if (old % step != 0 && Math.Abs(value - old) == step)
            value = Converter.StepFee(old, step, up: value > old);
        SetFee(value);
    }

    private void FeeSlider_ValueChanged(object sender, RangeBaseValueChangedEventArgs e)
    {
        if (!_ready || _syncing) return;
        // Ползунок кратен шагу; граница — целые проценты, тоже кратна любому шагу, Math.Min — на всякий случай
        var step = _settings.FeeStep;
        var hundredths = Converter.PercentToHundredths((decimal)e.NewValue);
        var snapped = (int)Math.Round(hundredths / (double)step, MidpointRounding.AwayFromZero) * step;
        SetFee(Math.Min(snapped, _settings.SliderMax));
    }

    /// <summary>Шаг и диапазон из настроек: стрелки NumberBox, ползунок (от 0 до границы) и подпись над ним.</summary>
    private void ApplyFeeStep()
    {
        var step = (double)Converter.HundredthsToPercent(_settings.FeeStep);
        var max = (double)Converter.HundredthsToPercent(_settings.SliderMax);
        FeeBox.SmallChange = step;
        // Смена Maximum сдвигает Value и вызывает ValueChanged — комиссию это менять не должно.
        // Комиссия больше границы не обрезается: ползунок просто стоит в крайнем положении.
        var wasSyncing = _syncing;
        _syncing = true;
        try
        {
            FeeSlider.Maximum = max;
            FeeSlider.TickFrequency = max / 10;
            FeeSlider.StepFrequency = step;
            FeeSlider.Value = Math.Min((double)Converter.HundredthsToPercent(_settings.FeeHundredths), max);
        }
        finally
        {
            _syncing = wasSyncing;
        }
        FeeSlider.Header = S.FeeSlider(Converter.LimitText(_settings.SliderMax), MoneyFormat.Percent(Converter.HundredthsToPercent(_settings.FeeStep)));
    }

    private void FeeModeButtons_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || FeeModeButtons.SelectedIndex < 0) return;
        _settings.FeeMode = FeeModeButtons.SelectedIndex == 0 ? FeeMode.Add : FeeMode.Subtract;
        UpdateFeeSummary();
        Recalculate();
    }

    // ---------- Сворачивание блока комиссии ----------

    private static readonly TimeSpan FeeAnimationDuration = TimeSpan.FromMilliseconds(300);
    private Storyboard? _feeStoryboard;

    private void FeeHeaderButton_Click(object sender, RoutedEventArgs e)
    {
        _settings.FeeExpanded = !_settings.FeeExpanded;
        AnimateFee(_settings.FeeExpanded);
    }

    /// <summary>Конечное состояние без анимации (при запуске и по окончании анимации).</summary>
    private void SetFeeExpandedState(bool expanded)
    {
        FeeContentHost.Height = expanded ? double.NaN : 0;
        FeeContent.Opacity = expanded ? 1 : 0;
        // Свёрнутые поля не должны получать фокус по Tab
        FeeContent.Visibility = expanded ? Visibility.Visible : Visibility.Collapsed;
        FeeChevronRotation.Angle = expanded ? 180 : 0;
        AutomationProperties.SetName(FeeHeaderButton, expanded ? S.CollapseFee : S.ExpandFee);
    }

    /// <summary>
    /// Плавно меняет высоту контейнера комиссии. Высота анимируется по-настоящему (dependent animation),
    /// поэтому раскладка пересчитывается каждый кадр и блок «Результат» сдвигается вместе с ней, без рывка.
    /// Повторный щелчок во время анимации разворачивает её с текущего положения.
    /// </summary>
    private void AnimateFee(bool expand)
    {
        // Текущие (возможно, промежуточные) значения — новая анимация стартует с них
        var fromHeight = FeeContentHost.ActualHeight;
        var fromOpacity = FeeContent.Opacity;
        var fromAngle = FeeChevronRotation.Angle;
        _feeStoryboard?.Stop();
        FeeContentHost.Height = fromHeight;
        FeeContent.Opacity = fromOpacity;
        FeeChevronRotation.Angle = fromAngle;

        double toHeight = 0;
        if (expand)
        {
            FeeContent.Visibility = Visibility.Visible;
            FeeContent.Measure(new Windows.Foundation.Size(FeeContentHost.ActualWidth, double.PositiveInfinity));
            toHeight = FeeContent.DesiredSize.Height;
        }

        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };
        var storyboard = new Storyboard();
        void Add(DependencyObject target, string property, double from, double to)
        {
            var animation = new DoubleAnimation
            {
                From = from,
                To = to,
                Duration = FeeAnimationDuration,
                EasingFunction = ease,
                EnableDependentAnimation = true,
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }
        Add(FeeContentHost, "Height", fromHeight, toHeight);
        Add(FeeContent, "Opacity", fromOpacity, expand ? 1 : 0);
        Add(FeeChevronRotation, "Angle", fromAngle, expand ? 180 : 0);

        storyboard.Completed += (_, _) =>
        {
            if (_feeStoryboard != storyboard) return;
            SetFeeExpandedState(expand); // сначала локальные значения, потом снимаем анимацию — без мигания
            storyboard.Stop();
            _feeStoryboard = null;
        };
        _feeStoryboard = storyboard;
        storyboard.Begin();
    }

    /// <summary>Размер комиссии в заголовке блока — виден и в свёрнутом виде.</summary>
    private void UpdateFeeSummary()
    {
        var sign = _settings.FeeMode == FeeMode.Add ? "+" : "−";
        FeeSummary.Text = $"{sign}{MoneyFormat.Percent(Converter.HundredthsToPercent(_settings.FeeHundredths))} %";
    }

    private void SetFee(int hundredths)
    {
        _settings.FeeHundredths = Math.Clamp(hundredths, 0, Converter.FeeMaxHundredths);
        SetFeeControls(_settings.FeeHundredths);
        UpdateFeeSummary();
        Recalculate();
    }

    private void SetFeeControls(int hundredths)
    {
        _syncing = true;
        try
        {
            var percent = (double)Converter.HundredthsToPercent(hundredths);
            FeeBox.Value = percent;
            FeeSlider.Value = Math.Min(percent, FeeSlider.Maximum);
        }
        finally
        {
            _syncing = false;
        }
    }

    // ---------- Расчёт ----------

    private void Recalculate()
    {
        var amount = Converter.ParseAmount(AmountBox.Text);
        if (_rates is null || amount is null)
        {
            _lastConversion = null;
            ResultGrid.Visibility = Visibility.Collapsed;
            ResultHint.Visibility = Visibility.Visible;
            ResultHint.Text = _rates is null
                ? S.WaitingRates(_settings.Source.Title())
                : string.IsNullOrWhiteSpace(AmountBox.Text) ? S.EnterAmount : S.InvalidAmount;
            return;
        }

        var c = Converter.Convert(amount.Value, _settings.Direction, _settings.FeeHundredths, _settings.FeeMode, _rates);
        _lastConversion = c;

        var to = c.Direction.To();
        var from = c.Direction.From();
        var sign = c.FeeMode == FeeMode.Add ? "+" : "−";

        WithoutFeeText.Text = MoneyFormat.Format(c.WithoutFee, to);
        FeeLabel.Text = $"{S.Fee} {sign}{MoneyFormat.Percent(c.FeePercent)} %";
        FeeText.Text = MoneyFormat.Format(c.Fee, to);
        FeeSourceText.Text = "≈ " + MoneyFormat.Format(c.FeeInSource, from);
        WithFeeText.Text = MoneyFormat.Format(c.WithFee, to);
        WithFeeSourceText.Text = "≈ " + MoneyFormat.Format(c.WithFeeInSource, from);

        SetCopyValue(CopyWithoutFee, MoneyFormat.Plain(c.WithoutFee, to));
        SetCopyValue(CopyFee, MoneyFormat.Plain(c.Fee, to));
        SetCopyValue(CopyWithFee, MoneyFormat.Plain(c.WithFee, to));

        // При комиссии 0 % строки о ней не нужны — остаётся только итог
        var feeRows = c.HasFee ? Visibility.Visible : Visibility.Collapsed;
        foreach (UIElement el in new UIElement[] { WithoutFeeLabel, WithoutFeeText, CopyWithoutFee, FeeLabel, FeeValuePanel, CopyFee })
            el.Visibility = feeRows;
        ResultGrid.RowSpacing = c.HasFee ? 10 : 0; // у пустых строк Grid иначе остаются отступы
        WithFeeLabel.Text = c.HasFee ? S.WithFee : S.Total;
        WithFeeSourceText.Visibility = feeRows; // при комиссии 0 % это просто введённая сумма

        ResultHint.Visibility = Visibility.Collapsed;
        ResultGrid.Visibility = Visibility.Visible;
    }

    // ---------- Настройки: страница, язык, тема, источник ----------

    private void SettingsButton_Click(object sender, RoutedEventArgs e) => ShowSettings(true);

    private void SettingsBack_Click(object sender, RoutedEventArgs e) => ShowSettings(false);

    /// <summary>Переход между конвертером и настройками: новая страница въезжает сбоку и проявляется.</summary>
    private void ShowSettings(bool show)
    {
        ScrollViewer from = show ? ConverterView : SettingsView;
        ScrollViewer to = show ? SettingsView : ConverterView;
        if (to.Visibility == Visibility.Visible) return;
        from.Visibility = Visibility.Collapsed;
        to.Visibility = Visibility.Visible;

        var ease = new ExponentialEase { EasingMode = EasingMode.EaseOut, Exponent = 6 };
        var storyboard = new Storyboard();
        void Add(DependencyObject target, string property, double fromValue, int ms)
        {
            var animation = new DoubleAnimation
            {
                From = fromValue,
                To = property == "Opacity" ? 1 : 0,
                Duration = TimeSpan.FromMilliseconds(ms),
                EasingFunction = ease,
            };
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            storyboard.Children.Add(animation);
        }
        Add(to, "Opacity", 0, 250);
        Add(to.RenderTransform, "X", show ? 48 : -48, 350);
        storyboard.Begin();

        if (show) SettingsBackButton.Focus(FocusState.Programmatic);
    }

    private RadioButton SourceRadio(RateSource source) => source switch
    {
        RateSource.CoinGecko => SourceCoinGecko,
        RateSource.Blockchain => SourceBlockchain,
        _ => SourceCoinbase,
    };

    private void LanguageBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing || LanguageBox.SelectedIndex < 0) return;
        _settings.Language = (AppLanguage)LanguageBox.SelectedIndex;
        ApplyLanguage();
        SettingsStore.Save(_settings);
        // Подпись «Как в системе» сменила язык — список пересобирается после обработки выбора, а не внутри неё
        DispatcherQueue.TryEnqueue(UpdateLanguageItems);
    }

    /// <summary>Список языков: названия языков постоянные, «Как в системе» — на текущем языке.</summary>
    private void UpdateLanguageItems()
    {
        _syncing = true;
        try
        {
            LanguageBox.ItemsSource = Enum.GetValues<AppLanguage>().Select(l => l.Label(S)).ToList();
            LanguageBox.SelectedIndex = (int)_settings.Language!.Value;
        }
        finally
        {
            _syncing = false;
        }
    }

    private void ThemeBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing || ThemeBox.SelectedIndex < 0) return;
        _settings.Theme = (AppTheme)ThemeBox.SelectedIndex;
        ApplyTheme();
        SettingsStore.Save(_settings);
    }

    /// <summary>Смена источника: курсы прежнего убираются и сразу запрашиваются новые.</summary>
    private void SourceRadio_Checked(object sender, RoutedEventArgs e)
    {
        if (!_ready || sender is not RadioButton { Tag: string tag } || !Enum.TryParse<RateSource>(tag, out var source)) return;
        if (source == _settings.Source) return;
        _settings.Source = source;
        SettingsStore.Save(_settings);

        _rates = null;
        _lastError = null;
        ErrorBar.IsOpen = false;
        ClearRates();
        UpdateFooter();
        Recalculate();
        _ = RefreshRatesAsync();
    }

    /// <summary>Все тексты на выбранном языке: статичные — через x:Bind, с параметрами — здесь.</summary>
    private void ApplyLanguage()
    {
        S = Strings.For(_settings.Language ?? AppLanguage.Ru);
        Bindings.Update();
        Title = S.AppTitle;

        foreach (var (card, _, pair) in PairCards())
        {
            ToolTipService.SetToolTip(card, S.UsePair(pair.Label()));
            AutomationProperties.SetName(card, S.UsePair(pair.Label()));
        }

        _syncing = true;
        try
        {
            ThemeBox.ItemsSource = new[] { S.ThemeSystem, S.ThemeLight, S.ThemeDark };
            ThemeBox.SelectedIndex = (int)_settings.Theme;
            RefreshBox.ItemsSource = AppSettings.RefreshIntervals.Select(S.Interval).ToList();
            RefreshBox.SelectedIndex = Array.IndexOf(AppSettings.RefreshIntervals, _settings.RefreshSeconds);
            FeeStepBox.ItemsSource = Converter.FeeSteps.Select(s => MoneyFormat.Percent(Converter.HundredthsToPercent(s)) + " %").ToList();
            FeeStepBox.SelectedIndex = Array.IndexOf(Converter.FeeSteps, _settings.FeeStep);
            SliderMaxBox.Value = (double)Converter.HundredthsToPercent(_settings.SliderMax);
            SliderMaxBox.Description = S.SliderMaxRange;
        }
        finally
        {
            _syncing = false;
        }

        UpdateFooter();
        if (_rates is not null) ShowRates(_rates); else ClearRates();
        if (_lastError is not null) ShowError();
        AutomationProperties.SetName(FeeHeaderButton, _settings.FeeExpanded ? S.CollapseFee : S.ExpandFee);
        ApplyFeeStep();
        UpdateDirectionUi();
        UpdateFeeSummary();
        Recalculate();
    }

    private void RefreshBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing || RefreshBox.SelectedIndex < 0) return;
        _settings.RefreshSeconds = AppSettings.RefreshIntervals[RefreshBox.SelectedIndex];
        ApplyRefreshInterval();
        UpdateFooter();
        SettingsStore.Save(_settings);
    }

    private void FeeStepBox_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (!_ready || _syncing || FeeStepBox.SelectedIndex < 0) return;
        _settings.FeeStep = Converter.FeeSteps[FeeStepBox.SelectedIndex];
        ApplyFeeStep();
        SettingsStore.Save(_settings);
    }

    /// <summary>
    /// Граница ползунка вводится вручную — целые проценты от 1, без верхнего предела; дробное число округляется.
    /// NumberBox применяет значение по Enter или при уходе из поля.
    /// </summary>
    private void SliderMaxBox_ValueChanged(NumberBox sender, NumberBoxValueChangedEventArgs args)
    {
        if (!_ready || _syncing) return;
        // Пустое поле — вернуть прежнее значение
        var max = double.IsNaN(args.NewValue)
            ? _settings.SliderMax
            : Converter.ClampSliderMax(Converter.PercentToHundredths((decimal)args.NewValue));
        _syncing = true;
        try
        {
            SliderMaxBox.Value = (double)Converter.HundredthsToPercent(max);
        }
        finally
        {
            _syncing = false;
        }
        if (max == _settings.SliderMax) return;
        _settings.SliderMax = max;
        ApplyFeeStep();
        SettingsStore.Save(_settings);
    }

    /// <summary>Интервал автообновления действует сразу: отсчёт до следующего запроса начинается заново.</summary>
    private void ApplyRefreshInterval()
    {
        _timer.Stop();
        if (_settings.RefreshSeconds <= 0) return; // только вручную
        _timer.Interval = TimeSpan.FromSeconds(_settings.RefreshSeconds);
        _timer.Start();
    }

    private void UpdateFooter()
    {
        var refresh = _settings.RefreshSeconds > 0
            ? S.AutoRefresh(S.Interval(_settings.RefreshSeconds))
            : S.ManualRefresh;
        FooterText.Text = S.Footer(_settings.Source.Host(), refresh);
    }

    /// <summary>Тема приложения: Default — как в системе (и следует за её сменой на лету).</summary>
    private void ApplyTheme()
    {
        RootGrid.RequestedTheme = _settings.Theme switch
        {
            AppTheme.Light => ElementTheme.Light,
            AppTheme.Dark => ElementTheme.Dark,
            _ => ElementTheme.Default,
        };
        UpdateCaptionButtons();
    }

    /// <summary>
    /// Кнопки «свернуть / развернуть / закрыть» рисует система, и тему приложения они сами не знают
    /// (заголовок свой, ExtendsContentIntoTitleBar) — красим их под текущую тему. Цвета — как у системных.
    /// </summary>
    private void UpdateCaptionButtons()
    {
        var dark = RootGrid.ActualTheme == ElementTheme.Dark;
        var bar = AppWindow.TitleBar;
        var foreground = dark ? Colors.White : Colors.Black;
        bar.ButtonBackgroundColor = Colors.Transparent;
        bar.ButtonInactiveBackgroundColor = Colors.Transparent;
        bar.ButtonForegroundColor = foreground;
        bar.ButtonHoverForegroundColor = foreground;
        bar.ButtonPressedForegroundColor = foreground;
        bar.ButtonInactiveForegroundColor = dark ? ColorHelper.FromArgb(0xFF, 0x71, 0x71, 0x71) : ColorHelper.FromArgb(0xFF, 0x99, 0x99, 0x99);
        bar.ButtonHoverBackgroundColor = dark ? ColorHelper.FromArgb(0x0F, 0xFF, 0xFF, 0xFF) : ColorHelper.FromArgb(0x09, 0x00, 0x00, 0x00);
        bar.ButtonPressedBackgroundColor = dark ? ColorHelper.FromArgb(0x0A, 0xFF, 0xFF, 0xFF) : ColorHelper.FromArgb(0x06, 0x00, 0x00, 0x00);
    }

    // ---------- Буфер обмена ----------

    private const string CopyGlyph = "";
    private const string CopiedGlyph = "";

    private void SetCopyValue(Button button, string value)
    {
        button.Tag = value;
        button.IsEnabled = true;
        ToolTipService.SetToolTip(button, S.CopyValue(value));
    }

    /// <summary>Копирует число из Tag кнопки; иконка на секунду меняется на галочку.</summary>
    private async void CopyButton_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string text } button || text.Length == 0) return;

        var package = new DataPackage();
        package.SetText(text);
        Clipboard.SetContent(package);
        try { Clipboard.Flush(); } catch { /* значение всё равно в буфере, пока приложение открыто */ }

        if (button.Content is FontIcon icon)
        {
            icon.Glyph = CopiedGlyph;
            await Task.Delay(1200);
            icon.Glyph = CopyGlyph;
        }
    }
}
