// 右键桌宠弹出的快捷调整面板：竖长条 + 下拉列表 + 开关，尽量省空间。
// 面板直接读写实时配置（不走设置页的草稿），改动即时生效。
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Markup;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Threading;

namespace BalancePet
{
    internal sealed class QuickPanel : Window
    {
        // 与设置卡片同源的紧凑控件样式；颜色占位符在 ParseStyles 里按当前主题替换。
        private const string StyleXaml = @"
<ResourceDictionary xmlns='http://schemas.microsoft.com/winfx/2006/xaml/presentation'
                    xmlns:x='http://schemas.microsoft.com/winfx/2006/xaml'>
  <Style x:Key='Btn' TargetType='Button'>
    <Setter Property='Foreground' Value='__FG2__'/>
    <Setter Property='FontSize' Value='10.5'/>
    <Setter Property='Height' Value='27'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='BorderBrush' Value='Transparent'/>
    <Setter Property='BorderThickness' Value='0'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='Button'>
          <Border x:Name='b' Background='__BTN__' CornerRadius='8' Padding='6,0'
                  BorderBrush='{TemplateBinding BorderBrush}' BorderThickness='{TemplateBinding BorderThickness}'>
            <ContentPresenter HorizontalAlignment='{TemplateBinding HorizontalContentAlignment}'
                              VerticalAlignment='{TemplateBinding VerticalContentAlignment}'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsMouseOver' Value='True'>
              <Setter TargetName='b' Property='Background' Value='__BTN_HOVER__'/>
            </Trigger>
            <Trigger Property='IsPressed' Value='True'>
              <Setter TargetName='b' Property='Background' Value='__ACCENT__'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Mini' TargetType='Button' BasedOn='{StaticResource Btn}'>
    <Setter Property='Height' Value='24'/>
    <Setter Property='FontSize' Value='10'/>
    <Setter Property='Margin' Value='0'/>
  </Style>
  <Style x:Key='Switch' TargetType='CheckBox'>
    <Setter Property='Foreground' Value='__FG2__'/>
    <Setter Property='FontSize' Value='10.5'/>
    <Setter Property='Margin' Value='0,3,8,3'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='CheckBox'>
          <StackPanel Orientation='Horizontal' Background='Transparent'>
            <Border x:Name='track' Width='32' Height='18' CornerRadius='9' Background='__TRACK__'>
              <Ellipse x:Name='knob' Width='12' Height='12' Fill='__MUTED__'
                       HorizontalAlignment='Left' Margin='3,0,0,0'/>
            </Border>
            <ContentPresenter Margin='7,0,0,0' VerticalAlignment='Center'/>
          </StackPanel>
          <ControlTemplate.Triggers>
            <Trigger Property='IsChecked' Value='True'>
              <Setter TargetName='track' Property='Background' Value='__ACCENT__'/>
              <Setter TargetName='knob' Property='HorizontalAlignment' Value='Right'/>
              <Setter TargetName='knob' Property='Margin' Value='0,0,3,0'/>
              <Setter TargetName='knob' Property='Fill' Value='#FFFFFF'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='ComboItem' TargetType='ComboBoxItem'>
    <Setter Property='Foreground' Value='__FG2__'/>
    <Setter Property='FontSize' Value='10.5'/>
    <Setter Property='HorizontalContentAlignment' Value='Stretch'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ComboBoxItem'>
          <Border x:Name='b' Background='Transparent' CornerRadius='6' Padding='7,5'>
            <ContentPresenter Content='{TemplateBinding Content}'
                              ContentTemplate='{TemplateBinding ContentTemplate}'
                              ContentStringFormat='{TemplateBinding ContentStringFormat}'
                              HorizontalAlignment='Stretch'/>
          </Border>
          <ControlTemplate.Triggers>
            <Trigger Property='IsHighlighted' Value='True'>
              <Setter TargetName='b' Property='Background' Value='__BTN_HOVER__'/>
            </Trigger>
            <Trigger Property='IsSelected' Value='True'>
              <Setter TargetName='b' Property='Background' Value='__ACCENT__'/>
              <Setter Property='Foreground' Value='#FFFFFF'/>
            </Trigger>
          </ControlTemplate.Triggers>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
  <Style x:Key='Combo' TargetType='ComboBox'>
    <Setter Property='Foreground' Value='__FG2__'/>
    <Setter Property='FontSize' Value='10.5'/>
    <Setter Property='Height' Value='27'/>
    <Setter Property='Cursor' Value='Hand'/>
    <Setter Property='FocusVisualStyle' Value='{x:Null}'/>
    <Setter Property='MaxDropDownHeight' Value='260'/>
    <Setter Property='ItemContainerStyle' Value='{StaticResource ComboItem}'/>
    <Setter Property='Template'>
      <Setter.Value>
        <ControlTemplate TargetType='ComboBox'>
          <Grid Background='Transparent'>
            <ToggleButton x:Name='ToggleButton' Focusable='False' ClickMode='Press'
                          IsChecked='{Binding IsDropDownOpen, Mode=TwoWay, RelativeSource={RelativeSource TemplatedParent}}'>
              <ToggleButton.Template>
                <ControlTemplate TargetType='ToggleButton'>
                  <Border x:Name='bd' Background='__BTN__' CornerRadius='8'
                          BorderBrush='__BORDER__' BorderThickness='1'>
                    <TextBlock Text='▾' HorizontalAlignment='Right' VerticalAlignment='Center'
                               Margin='0,0,8,0' Foreground='__MUTED__' FontSize='9'/>
                  </Border>
                  <ControlTemplate.Triggers>
                    <Trigger Property='IsMouseOver' Value='True'>
                      <Setter TargetName='bd' Property='Background' Value='__BTN_HOVER__'/>
                    </Trigger>
                  </ControlTemplate.Triggers>
                </ControlTemplate>
              </ToggleButton.Template>
            </ToggleButton>
            <ContentPresenter Content='{TemplateBinding SelectionBoxItem}'
                              ContentTemplate='{TemplateBinding SelectionBoxItemTemplate}'
                              ContentStringFormat='{TemplateBinding SelectionBoxItemStringFormat}'
                              Margin='9,0,24,0' VerticalAlignment='Center' IsHitTestVisible='False'/>
            <Popup x:Name='PART_Popup' IsOpen='{TemplateBinding IsDropDownOpen}'
                   Placement='Bottom' AllowsTransparency='True' Focusable='False'
                   MaxHeight='{TemplateBinding MaxDropDownHeight}'
                   MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}'
                   PlacementTarget='{Binding RelativeSource={RelativeSource TemplatedParent}}'>
              <Border Background='__POPUP__' BorderBrush='__BORDER__' BorderThickness='1'
                      CornerRadius='8' Margin='0,4,0,0' Padding='3'
                      MinWidth='{Binding ActualWidth, RelativeSource={RelativeSource TemplatedParent}}'>
                <ScrollViewer VerticalScrollBarVisibility='Auto'
                              HorizontalScrollBarVisibility='Disabled' CanContentScroll='False'>
                  <ItemsPresenter/>
                </ScrollViewer>
              </Border>
            </Popup>
          </Grid>
        </ControlTemplate>
      </Setter.Value>
    </Setter>
  </Style>
</ResourceDictionary>";

        private const double CardWidth = 240;
        private const double ShadowPad = 18;

        private readonly Config cfg;
        private readonly Engine engine;
        private readonly DispatcherTimer statusTimer = new DispatcherTimer();
        private PetWindow anchor;
        private ResourceDictionary styles;
        private string themeKey = "";
        private ScrollViewer scroller;
        private ComboBox roleCombo;
        private ComboBox actionCombo;
        private ComboBox cloneCombo;
        private ComboBox sizeCombo;
        private ComboBox opacityCombo;
        private CheckBox topmostChk;
        private CheckBox actionsChk;
        private CheckBox walkChk;
        private CheckBox cloneAutoChk;
        private TextBlock statusText;
        private TextBlock runwayText;
        private Button focusBtn;
        private Button sleepBtn;
        private ComboBox focusCombo;
        private readonly List<int> focusMinuteValues = new List<int>();
        private readonly List<string> roleValues = new List<string>();
        private readonly List<string> actionKeys = new List<string>();
        private readonly List<double> sizeValues = new List<double>();
        private readonly List<double> opacityValues = new List<double>();
        private bool updating;
        private bool suppressDeactivate;
        private DateTime shownAt = DateTime.MinValue;

        public QuickPanel(Config config, Engine engineRef)
        {
            cfg = config;
            engine = engineRef;
            Title = "快捷调整";
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = null;
            Topmost = true;
            ShowInTaskbar = false;
            ShowActivated = true;
            ResizeMode = ResizeMode.NoResize;
            SizeToContent = SizeToContent.Height;
            Width = CardWidth + ShadowPad * 2;
            FontFamily = SystemFonts.MessageFontFamily;
            FocusVisualStyle = null;
            Deactivated += delegate
            {
                if (suppressDeactivate) return;
                // 桌宠窗口本身不抢焦点，Activate() 偶尔会失败并立刻触发 Deactivated；
                // 刚显示出来的 500ms 内不当成“点到了别处”，否则面板会一闪就没。
                if ((DateTime.UtcNow - shownAt).TotalMilliseconds < 500) return;
                Hide();
            };
            KeyDown += delegate(object sender, KeyEventArgs e)
            {
                if (e.Key == Key.Escape) Hide();
            };
            MouseRightButtonUp += delegate { Hide(); };
            statusTimer.Interval = TimeSpan.FromMilliseconds(1600);
            statusTimer.Tick += delegate
            {
                statusTimer.Stop();
                if (statusText != null) statusText.Text = "";
            };
        }

        public bool IsShown
        {
            get { return Visibility == Visibility.Visible; }
        }

        public bool HasOpenDropDown { get; private set; }

        public DateTime LastHiddenAt = DateTime.MinValue;

        public void ShowFor(PetWindow pet)
        {
            anchor = pet;
            string key = cfg.GetString("ui", "theme", "system") + "|"
                + cfg.GetString("bubble", "color1", "#4B6BFB");
            if (Content == null || !string.Equals(key, themeKey, StringComparison.Ordinal))
            {
                themeKey = key;
                Build();
            }
            UpdateControls();
            shownAt = DateTime.UtcNow;
            Show();
            Activate();
            UpdateLayout();
            PositionToAnchor();
        }

        /// <summary>快捷面板也是置顶窗口，跟随引擎的置顶看门狗一起重新声明。</summary>
        public void ReassertTopmost()
        {
            if (!IsShown) return;
            IntPtr handle = new WindowInteropHelper(this).Handle;
            if (handle == IntPtr.Zero) return;
            Native.SetWindowPos(handle, Native.HWND_TOPMOST, 0, 0, 0, 0,
                Native.SWP_NOMOVE | Native.SWP_NOSIZE | Native.SWP_NOACTIVATE | Native.SWP_NOOWNERZORDER);
        }

        public new void Hide()
        {
            if (Visibility == Visibility.Visible) LastHiddenAt = DateTime.UtcNow;
            HasOpenDropDown = false;
            statusTimer.Stop();
            base.Hide();
        }

        private void Build()
        {
            ThemePalette palette = BubbleTheme.Resolve(cfg.GetString("ui", "theme", "system"), cfg);
            Color accent = ParseColor(cfg.GetString("bubble", "color1", "#4B6BFB"),
                Color.FromRgb(0x4B, 0x6B, 0xFB));
            styles = ParseStyles(palette, accent);

            Border card = new Border();
            card.CornerRadius = new CornerRadius(16);
            card.BorderThickness = new Thickness(1);
            card.Padding = new Thickness(14, 12, 14, 13);
            card.Background = new SolidColorBrush(palette.Card);
            card.BorderBrush = new SolidColorBrush(palette.Border);
            card.SnapsToDevicePixels = true;
            DropShadowEffect shadow = new DropShadowEffect();
            shadow.BlurRadius = 20;
            shadow.ShadowDepth = 4;
            shadow.Opacity = 0.30;
            shadow.Color = Colors.Black;
            card.Effect = shadow;

            StackPanel stack = new StackPanel();

            DockPanel header = new DockPanel();
            header.Margin = new Thickness(0, 0, 0, 2);
            Button close = MakeButton("×", 24, styles["Mini"] as Style);
            close.FontSize = 14;
            close.Click += delegate { Hide(); };
            DockPanel.SetDock(close, Dock.Right);
            header.Children.Add(close);
            Button minimize = MakeButton("–", 24, styles["Mini"] as Style);
            minimize.FontSize = 14;
            minimize.ToolTip = "最小化；单击小头像展开";
            AutomationProperties.SetAutomationId(minimize, "QuickMinimize");
            minimize.Click += delegate
            {
                PetWindow pet = TargetPet();
                Hide();
                engine.Minimize(pet);
            };
            DockPanel.SetDock(minimize, Dock.Right);
            header.Children.Add(minimize);
            Button full = MakeButton("全部设置", 66, styles["Mini"] as Style);
            full.Margin = new Thickness(0, 0, 6, 0);
            full.Click += delegate
            {
                Hide();
                engine.ShowPanel(TargetPet());
            };
            DockPanel.SetDock(full, Dock.Right);
            header.Children.Add(full);
            TextBlock titleText = MakeText("快捷调整", 13, FontWeights.Bold, palette.Title);
            titleText.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(titleText);
            stack.Children.Add(header);
            stack.Children.Add(Divider(palette));
            runwayText = MakeText("", 9.5, FontWeights.Normal, palette.Muted);
            runwayText.Margin = new Thickness(1, 0, 0, 5);
            runwayText.TextWrapping = TextWrapping.Wrap;
            stack.Children.Add(runwayText);

            roleCombo = MakeCombo();
            AutomationProperties.SetAutomationId(roleCombo, "QuickRole");
            roleCombo.ToolTip = "切换桌宠样式；列表包含 roles 目录下的全部角色";
            roleCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int index = roleCombo.SelectedIndex;
                if (index < 0 || index >= roleValues.Count) return;
                ApplyRole(roleValues[index]);
            };
            stack.Children.Add(ComboRow("样式", roleCombo, palette.Muted));

            actionCombo = MakeCombo();
            AutomationProperties.SetAutomationId(actionCombo, "QuickAction");
            actionCombo.ToolTip = "选中后桌宠会一直重复该动作；选「不固定」恢复自动动作";
            actionCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int index = actionCombo.SelectedIndex;
                PetWindow pet = TargetPet();
                string role = pet != null ? pet.Role : cfg.GetString("", "role", "");
                if (index <= 0)
                {
                    SetPinnedAction(role, "", false);
                    UpdateControls();
                    FlashStatus("已恢复自动动作");
                    return;
                }
                if (index >= actionKeys.Count) return;
                string key = actionKeys[index];
                SetPinnedAction(role, key, true);
                string label = pet != null ? pet.ActionLabel(key) : Engine.ActionName(key);
                UpdateControls();
                FlashStatus("已固定动作：" + label);
            };
            stack.Children.Add(ComboRow("动作", actionCombo, palette.Muted));

            cloneCombo = MakeCombo();
            AutomationProperties.SetAutomationId(cloneCombo, "QuickClone");
            cloneCombo.ToolTip = "选择分身数量";
            cloneCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int target = cloneCombo.SelectedIndex + 1;
                if (target < 1) return;
                while (engine.Pets.Count < target) engine.AddClone();
                while (engine.Pets.Count > target) engine.RemoveClone();
                UpdateControls();
            };
            stack.Children.Add(ComboRow("分身", cloneCombo, palette.Muted));

            sizeCombo = MakeCombo();
            AutomationProperties.SetAutomationId(sizeCombo, "QuickSize");
            sizeCombo.ToolTip = "只调整右键的这只桌宠；Ctrl+滚轮也可缩放任意一只";
            sizeCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int index = sizeCombo.SelectedIndex;
                if (index < 0 || index >= sizeValues.Count) return;
                double value = sizeValues[index];
                PetWindow target = TargetPet();
                if (target != null)
                {
                    target.SetScale(value, true);
                    string roleKey = string.IsNullOrEmpty(target.Role) ? "__mascot" : target.Role;
                    cfg.Set("roleScales", roleKey, target.Scale);
                    cfg.Set("", "scale", target.Scale);
                    engine.SyncDraftValue("roleScales", roleKey, target.Scale);
                    engine.SyncDraftValue("", "scale", target.Scale);
                }
                else
                {
                    cfg.Set("", "scale", value);
                    engine.SyncDraftValue("", "scale", value);
                }
                cfg.Save();
                engine.Bubble.Position(true);
                UpdateControls();
            };
            stack.Children.Add(ComboRow("大小", sizeCombo, palette.Muted));

            opacityCombo = MakeCombo();
            AutomationProperties.SetAutomationId(opacityCombo, "QuickOpacity");
            opacityCombo.ToolTip = "调整所有桌宠的不透明度";
            opacityCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int index = opacityCombo.SelectedIndex;
                if (index < 0 || index >= opacityValues.Count) return;
                double value = opacityValues[index];
                cfg.Set("", "opacity", value);
                engine.SyncDraftValue("", "opacity", value);
                foreach (PetWindow pet in engine.Pets) pet.Opacity = value;
                cfg.Save();
                UpdateControls();
            };
            stack.Children.Add(ComboRow("不透明度", opacityCombo, palette.Muted));
            focusCombo = MakeCombo();
            AutomationProperties.SetAutomationId(focusCombo, "QuickFocusMinutes");
            focusCombo.ToolTip = "专注时长，下一次开始专注时生效";
            focusCombo.SelectionChanged += delegate
            {
                if (updating) return;
                int index = focusCombo.SelectedIndex;
                if (index < 0 || index >= focusMinuteValues.Count) return;
                int minutes = focusMinuteValues[index];
                engine.SetFocusMinutes(minutes);
                UpdateControls();
            };
            stack.Children.Add(ComboRow("专注", focusCombo, palette.Muted));
            stack.Children.Add(Divider(palette));

            stack.Children.Add(SectionHeader("开关", palette, accent));
            Grid toggles = new Grid();
            toggles.Margin = new Thickness(0, 1, 0, 0);
            toggles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toggles.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            toggles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            toggles.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            topmostChk = MakeSwitch("置顶");
            actionsChk = MakeSwitch("自动动作");
            walkChk = MakeSwitch("散步");
            cloneAutoChk = MakeSwitch("自动分裂");
            topmostChk.ToolTip = "让桌宠和气泡不被其它窗口盖住";
            actionsChk.ToolTip = "空闲时自动播放小动作";
            walkChk.ToolTip = "自动在桌面上散步";
            cloneAutoChk.ToolTip = "按设定间隔自动增加/收回分身";
            topmostChk.Checked += delegate { if (!updating) engine.SetPetTopmost(true); };
            topmostChk.Unchecked += delegate { if (!updating) engine.SetPetTopmost(false); };
            actionsChk.Checked += delegate { if (!updating) SetFlag("actions", "enabled", true); };
            actionsChk.Unchecked += delegate { if (!updating) SetFlag("actions", "enabled", false); };
            walkChk.Checked += delegate { if (!updating) SetFlag("walk", "enabled", true); };
            walkChk.Unchecked += delegate { if (!updating) SetFlag("walk", "enabled", false); };
            cloneAutoChk.Checked += delegate { if (!updating) SetFlag("clones", "auto", true); };
            cloneAutoChk.Unchecked += delegate { if (!updating) SetFlag("clones", "auto", false); };
            AddToggle(toggles, topmostChk, 0, 0);
            AddToggle(toggles, actionsChk, 0, 1);
            AddToggle(toggles, walkChk, 1, 0);
            AddToggle(toggles, cloneAutoChk, 1, 1);
            stack.Children.Add(toggles);
            stack.Children.Add(Divider(palette));
            focusBtn = MakeButton("专注", 200, styles["Mini"] as Style);
            focusBtn.Height = 28;
            focusBtn.Margin = new Thickness(0, 1, 0, 2);
            focusBtn.ToolTip = "进入专注模式；期间桌宠不随机走动，结束后提醒你";
            AutomationProperties.SetAutomationId(focusBtn, "QuickFocus");
            focusBtn.Click += delegate
            {
                engine.ToggleFocus();
                Hide();
            };
            stack.Children.Add(focusBtn);

            // 对齐 dsh-pet 右键菜单的「睡觉 / 起来」与「回到初始位置」。
            Grid life = new Grid();
            life.Margin = new Thickness(0, 0, 0, 2);
            life.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            life.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            sleepBtn = MakeButton("睡觉", 96, styles["Mini"] as Style);
            sleepBtn.Height = 28;
            sleepBtn.Margin = new Thickness(0, 0, 3, 0);
            sleepBtn.ToolTip = "手动打个盹；再点「起来」唤醒。作息与离开自动睡觉仍按设置页执行";
            AutomationProperties.SetAutomationId(sleepBtn, "QuickSleep");
            sleepBtn.Click += delegate
            {
                engine.ToggleManualSleep();
                UpdateControls();
            };
            life.Children.Add(sleepBtn);
            Button homeBtn = MakeButton("回原位", 96, styles["Mini"] as Style);
            homeBtn.Height = 28;
            homeBtn.Margin = new Thickness(3, 0, 0, 0);
            homeBtn.ToolTip = "把桌宠放回启动时的默认位置（主屏右下角）";
            AutomationProperties.SetAutomationId(homeBtn, "QuickHome");
            homeBtn.Click += delegate
            {
                engine.SendPetHome(TargetPet());
                Hide();
            };
            Grid.SetColumn(homeBtn, 1);
            life.Children.Add(homeBtn);
            stack.Children.Add(life);

            Button petBtn = MakeButton("摸摸头 +1", 200, styles["Mini"] as Style);
            petBtn.Height = 28;
            petBtn.Margin = new Thickness(0, 0, 0, 2);
            petBtn.ToolTip = "摸一下桌宠，亲密度 +1；连续快速点桌宠 5 次也会触发";
            AutomationProperties.SetAutomationId(petBtn, "QuickPet");
            petBtn.Click += delegate
            {
                engine.Pet(TargetPet());
                UpdateControls();
                FlashStatus("亲密度 +1（" + engine.Affection.ToString(CultureInfo.InvariantCulture) + "）");
            };
            stack.Children.Add(petBtn);

            Grid actions = new Grid();
            actions.Margin = new Thickness(0, 4, 0, 0);
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            actions.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Button refresh = MakeButton("刷新余额", 84, styles["Mini"] as Style);
            refresh.Click += delegate
            {
                engine.Data.Refresh();
                FlashStatus("已请求刷新余额…");
            };
            actions.Children.Add(refresh);
            Button whisper = MakeButton("碎碎念", 54, styles["Mini"] as Style);
            whisper.Margin = new Thickness(0, 0, 4, 0);
            whisper.ToolTip = "让桌宠说一句台词（本地台词库）";
            AutomationProperties.SetAutomationId(whisper, "QuickWhisper");
            whisper.Click += delegate
            {
                Hide();
                engine.SayQuip(TargetPet());
            };
            Grid.SetColumn(whisper, 1);
            actions.Children.Add(whisper);
            Button quit = MakeButton("退出", 54, styles["Mini"] as Style);
            quit.Foreground = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
            quit.BorderBrush = new SolidColorBrush(Color.FromRgb(0xE5, 0x48, 0x4D));
            quit.BorderThickness = new Thickness(1);
            quit.Click += delegate { ConfirmQuit(); };
            Grid.SetColumn(quit, 2);
            actions.Children.Add(quit);
            stack.Children.Add(actions);

            statusText = MakeText("", 9.5, FontWeights.Normal, palette.Muted);
            statusText.Margin = new Thickness(1, 5, 0, 0);
            stack.Children.Add(statusText);

            scroller = new ScrollViewer();
            scroller.Focusable = false;
            scroller.FocusVisualStyle = null;
            scroller.VerticalScrollBarVisibility = ScrollBarVisibility.Auto;
            scroller.HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled;
            scroller.Content = stack;
            card.Child = scroller;

            Grid root = new Grid();
            root.Margin = new Thickness(ShadowPad);
            root.Children.Add(card);
            Content = root;
        }

        private void ApplyRole(string role)
        {
            cfg.Set("", "role", role);
            cfg.Set("roles", "random", false);
            engine.SyncDraftValue("", "role", role);
            engine.SyncDraftValue("roles", "random", false);
            cfg.Save();
            foreach (PetWindow pet in engine.Pets) pet.ApplyRole(role);
            UpdateControls();
            UpdateLayout();
            PositionToAnchor();
        }

        private void SetFlag(string section, string key, bool value)
        {
            cfg.Set(section, key, value);
            engine.SyncDraftValue(section, key, value);
            cfg.Save();
        }

        /// <summary>把某个动作固定为角色的默认动作（enabled=false 时恢复自动动作）。</summary>
        private void SetPinnedAction(string role, string action, bool enabled)
        {
            ActionPinSettings.Set(cfg, role, action, enabled);
            engine.SyncDraftValue("actionPin", ActionPinSettings.RoleKey(role),
                ActionPinSettings.Item(action, enabled));
            cfg.Save();
        }

        private void UpdateControls()
        {
            updating = true;
            try
            {
                PetWindow pet = TargetPet();

                // 样式：内置 + roles 目录下的全部角色。
                roleValues.Clear();
                roleCombo.Items.Clear();
                roleValues.Add("");
                roleCombo.Items.Add("内置小鲸鱼");
                foreach (string role in AppPaths.RoleFiles())
                {
                    if (string.IsNullOrEmpty(role) || roleValues.Contains(role)) continue;
                    roleValues.Add(role);
                    roleCombo.Items.Add(role);
                }
                string currentRole = pet != null ? pet.Role : cfg.GetString("", "role", "");
                int roleIndex = -1;
                for (int i = 0; i < roleValues.Count; i++)
                {
                    if (string.Equals(roleValues[i], currentRole, StringComparison.OrdinalIgnoreCase))
                    {
                        roleIndex = i;
                        break;
                    }
                }
                if (roleIndex < 0 && !string.IsNullOrEmpty(currentRole))
                {
                    roleValues.Add(currentRole);
                    roleCombo.Items.Add(currentRole + "（缺失）");
                    roleIndex = roleValues.Count - 1;
                }
                roleCombo.SelectedIndex = Math.Max(0, roleIndex);

                // 动作：不固定 + 全部动作；选中即固定为该角色的默认动作。
                actionKeys.Clear();
                actionCombo.Items.Clear();
                actionKeys.Add("");
                actionCombo.Items.Add("不固定（自动动作）");
                if (pet != null && pet.UsesPackActions)
                {
                    foreach (string key in pet.PackActionKeys()) AddAction(key, pet.ActionLabel(key));
                }
                else
                {
                    foreach (string key in PetWindow.ActionKeys) AddAction(key, Engine.ActionName(key));
                }
                string pinnedAction = pet != null ? pet.PinnedActionKey() : "";
                int pinnedIndex = 0;
                if (!string.IsNullOrEmpty(pinnedAction))
                {
                    for (int i = 0; i < actionKeys.Count; i++)
                    {
                        if (string.Equals(actionKeys[i], pinnedAction, StringComparison.Ordinal))
                        {
                            pinnedIndex = i;
                            break;
                        }
                    }
                }
                actionCombo.SelectedIndex = pinnedIndex;

                // 分身数量。
                cloneCombo.Items.Clear();
                int count = engine.Pets.Count;
                int cap = engine.CloneCap();
                int max = Math.Max(cap, count);
                for (int n = 1; n <= max; n++)
                {
                    cloneCombo.Items.Add(n.ToString(CultureInfo.InvariantCulture) + " 只");
                }
                cloneCombo.SelectedIndex = Math.Max(0, Math.Min(max, count) - 1);

                // 大小：常用档位，当前值不在档位里时补一项。
                double currentScale = pet != null ? pet.Scale : cfg.GetNumber("", "scale", 1.0);
                currentScale = Math.Max(0.4, Math.Min(2.6, currentScale));
                sizeValues.Clear();
                sizeCombo.Items.Clear();
                double[] sizePresets = new double[] { 0.5, 0.75, 1.0, 1.25, 1.5, 1.75, 2.0, 2.25, 2.5 };
                foreach (double preset in sizePresets) AddSizeValue(preset);
                if (!HasSizeValue(currentScale)) AddSizeValue(currentScale);
                sizeValues.Sort();
                for (int i = 0; i < sizeValues.Count; i++)
                {
                    sizeCombo.Items.Add(Math.Round(sizeValues[i] * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
                }
                sizeCombo.SelectedIndex = FindSizeIndex(currentScale);

                // 不透明度。
                double currentOpacity = cfg.GetNumber("", "opacity", 1.0);
                currentOpacity = Math.Max(0.4, Math.Min(1.0, currentOpacity));
                opacityValues.Clear();
                opacityCombo.Items.Clear();
                for (int percent = 40; percent <= 100; percent += 10)
                {
                    AddOpacityValue(percent / 100.0);
                }
                if (!HasOpacityValue(currentOpacity)) AddOpacityValue(currentOpacity);
                opacityValues.Sort();
                for (int i = 0; i < opacityValues.Count; i++)
                {
                    opacityCombo.Items.Add(
                        Math.Round(opacityValues[i] * 100).ToString("0", CultureInfo.InvariantCulture) + "%");
                }
                opacityCombo.SelectedIndex = FindOpacityIndex(currentOpacity);

                topmostChk.IsChecked = cfg.GetFlagAt("ui.petTopmost", true);
                actionsChk.IsChecked = cfg.GetFlag("actions", "enabled", true);
                walkChk.IsChecked = cfg.GetFlag("walk", "enabled", true);
                cloneAutoChk.IsChecked = cfg.GetFlagAt("clones.auto", true);
                if (focusCombo != null)
                {
                    int selected = engine.FocusMinutes;
                    focusMinuteValues.Clear();
                    focusCombo.Items.Clear();
                    int[] presets = new int[] { 5, 10, 15, 20, 25, 30, 45, 60, 90 };
                    foreach (int minutes in presets)
                    {
                        focusMinuteValues.Add(minutes);
                        focusCombo.Items.Add(minutes.ToString(CultureInfo.InvariantCulture) + " 分钟");
                    }
                    int index = focusMinuteValues.IndexOf(selected);
                    if (index < 0)
                    {
                        focusMinuteValues.Add(selected);
                        focusCombo.Items.Add(selected.ToString(CultureInfo.InvariantCulture) + " 分钟");
                        index = focusMinuteValues.Count - 1;
                    }
                    focusCombo.SelectedIndex = index;
                    focusCombo.IsEnabled = !engine.FocusActive;
                }
                RunwayInfo runway = engine.CurrentRunway();
                if (runwayText != null)
                {
                    runwayText.Text = runway.HasData
                        ? "续航：约 " + Math.Ceiling(runway.Days).ToString("0", CultureInfo.InvariantCulture)
                            + " 天（日均 " + Fmt.Money(runway.Average, runway.Currency) + "）"
                        : "续航：数据不足";
                    if (engine.CheckInStreak > 0)
                        runwayText.Text += " · 陪伴 " + engine.CheckInStreak.ToString(CultureInfo.InvariantCulture) + " 天";
                    runwayText.Text += " · 亲密度 " + engine.Affection.ToString(CultureInfo.InvariantCulture);
                }
                if (focusBtn != null)
                {
                    focusBtn.Content = engine.FocusActive
                        ? "结束专注"
                        : "专注 " + engine.FocusMinutes.ToString(CultureInfo.InvariantCulture) + " 分钟";
                }
                if (sleepBtn != null)
                {
                    sleepBtn.Content = engine.ManualSleeping ? "起来" : "睡觉";
                }
                statusText.Text = "";
            }
            finally
            {
                updating = false;
            }
        }

        private void AddAction(string key, string label)
        {
            if (string.IsNullOrEmpty(key) || actionKeys.Contains(key)) return;
            actionKeys.Add(key);
            actionCombo.Items.Add(label);
        }

        private void AddSizeValue(double value)
        {
            foreach (double existing in sizeValues)
            {
                if (Math.Abs(existing - value) < 0.005) return;
            }
            sizeValues.Add(Math.Round(value, 3));
        }

        private bool HasSizeValue(double value)
        {
            foreach (double existing in sizeValues)
            {
                if (Math.Abs(existing - value) < 0.005) return true;
            }
            return false;
        }

        private int FindSizeIndex(double value)
        {
            for (int i = 0; i < sizeValues.Count; i++)
            {
                if (Math.Abs(sizeValues[i] - value) < 0.005) return i;
            }
            return 0;
        }

        private void AddOpacityValue(double value)
        {
            foreach (double existing in opacityValues)
            {
                if (Math.Abs(existing - value) < 0.005) return;
            }
            opacityValues.Add(Math.Round(value, 2));
        }

        private bool HasOpacityValue(double value)
        {
            foreach (double existing in opacityValues)
            {
                if (Math.Abs(existing - value) < 0.005) return true;
            }
            return false;
        }

        private int FindOpacityIndex(double value)
        {
            for (int i = 0; i < opacityValues.Count; i++)
            {
                if (Math.Abs(opacityValues[i] - value) < 0.005) return i;
            }
            return 0;
        }

        private void PositionToAnchor()
        {
            PetWindow pet = TargetPet();
            if (pet == null) return;
            // 面板贴着可见身体，不用整窗：素材自带的透明边距不算，否则面板会和桌宠隔开一截。
            // 最小化时整个小圆标都是可见的，按整窗对齐。
            Rect hit = pet.Minimized
                ? new Rect(pet.X, pet.Y, pet.Width, pet.Height)
                : pet.HitRect;
            double px = hit.Left;
            double py = hit.Top;
            double pw = hit.Width;
            double ph = hit.Height;
            ScreenArea area = ScreenArea.ForPoint(px + pw / 2, py + ph / 2);
            if (scroller != null)
            {
                // 小屏时让内容内部滚动，而不是把整块卡片顶出屏幕。
                double max = Math.Max(220, (area.Bottom - area.Top) - ShadowPad * 2 - 48);
                if (Math.Abs(scroller.MaxHeight - max) > 0.5)
                {
                    scroller.MaxHeight = max;
                    UpdateLayout();
                }
            }
            double height = ActualHeight > 0 ? ActualHeight : 400;
            // 卡片默认放在桌宠右侧，放不下就翻到左侧。
            double cardX = px + pw + 10;
            if (cardX + CardWidth > area.Right - 4) cardX = px - CardWidth - 10;
            cardX = Math.Max(area.Left + 4, Math.Min(cardX, area.Right - CardWidth - 4));
            double cardY = Math.Max(area.Top + 4,
                Math.Min(py, area.Bottom - height + ShadowPad * 2 - 4));
            Left = Math.Round(cardX - ShadowPad, 1);
            Top = Math.Round(cardY - ShadowPad, 1);
        }

        private void ConfirmQuit()
        {
            MessageBoxResult result;
            suppressDeactivate = true;
            try
            {
                result = MessageBox.Show(this,
                    "退出后桌宠与余额提醒都会停止运行。", "退出桌宠",
                    MessageBoxButton.YesNo, MessageBoxImage.Question);
            }
            finally
            {
                suppressDeactivate = false;
            }
            if (result == MessageBoxResult.Yes) engine.Quit();
        }

        private void FlashStatus(string text)
        {
            if (statusText == null) return;
            statusText.Text = text;
            statusTimer.Stop();
            statusTimer.Start();
        }

        private PetWindow TargetPet()
        {
            if (anchor != null && engine.Pets.Contains(anchor)) return anchor;
            return engine.Pets.Count > 0 ? engine.Pets[0] : null;
        }

        private ComboBox MakeCombo()
        {
            ComboBox combo = new ComboBox();
            combo.Style = styles["Combo"] as Style;
            combo.Height = 27;
            combo.MaxDropDownHeight = 260;
            combo.HorizontalAlignment = HorizontalAlignment.Stretch;
            combo.VerticalAlignment = VerticalAlignment.Center;
            combo.Margin = new Thickness(0);
            // 下拉列表是独立弹窗：打开期间不要因为焦点变化把整块面板收起，
            // 也不要让置顶看门狗把面板再抬到下拉列表上面。
            combo.DropDownOpened += delegate
            {
                suppressDeactivate = true;
                HasOpenDropDown = true;
            };
            combo.DropDownClosed += delegate
            {
                suppressDeactivate = false;
                HasOpenDropDown = false;
            };
            return combo;
        }

        private CheckBox MakeSwitch(string text)
        {
            CheckBox box = new CheckBox();
            box.Content = text;
            box.Style = styles["Switch"] as Style;
            return box;
        }

        private static void AddToggle(Grid grid, CheckBox box, int row, int column)
        {
            Grid.SetRow(box, row);
            Grid.SetColumn(box, column);
            box.HorizontalAlignment = HorizontalAlignment.Left;
            grid.Children.Add(box);
        }

        private static FrameworkElement SectionHeader(string text, ThemePalette palette, Color accent)
        {
            StackPanel panel = new StackPanel();
            panel.Orientation = Orientation.Horizontal;
            panel.Margin = new Thickness(1, 8, 0, 3);
            Border bar = new Border();
            bar.Width = 3;
            bar.Height = 11;
            bar.CornerRadius = new CornerRadius(2);
            bar.Background = new SolidColorBrush(accent);
            bar.Margin = new Thickness(0, 0, 6, 0);
            panel.Children.Add(bar);
            TextBlock label = MakeText(text, 10, FontWeights.SemiBold, palette.Muted);
            label.VerticalAlignment = VerticalAlignment.Center;
            panel.Children.Add(label);
            return panel;
        }

        private static Border Divider(ThemePalette palette)
        {
            Border line = new Border();
            line.Height = 1;
            line.Margin = new Thickness(0, 7, 0, 0);
            line.Background = new SolidColorBrush(BubbleTokens.WithAlpha(palette.Border,
                palette.Dark ? (byte)60 : (byte)40));
            return line;
        }

        private static Grid ComboRow(string label, ComboBox combo, Color labelColor)
        {
            Grid row = new Grid();
            row.Margin = new Thickness(0, 5, 0, 0);
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(46) });
            row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            TextBlock text = MakeText(label, 10.5, FontWeights.SemiBold, labelColor);
            text.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(text);
            Grid.SetColumn(combo, 1);
            row.Children.Add(combo);
            return row;
        }

        private static Button MakeButton(string text, double width, Style style)
        {
            Button button = new Button();
            button.Content = text;
            if (width > 0) button.Width = width;
            button.Style = style;
            return button;
        }

        private static TextBlock MakeText(string text, double size, FontWeight weight, Color color)
        {
            TextBlock block = new TextBlock();
            block.Text = text;
            block.FontSize = size;
            block.FontWeight = weight;
            block.Foreground = new SolidColorBrush(color);
            return block;
        }

        private static ResourceDictionary ParseStyles(ThemePalette palette, Color accent)
        {
            string xaml = StyleXaml
                .Replace("__ACCENT__", ToHex(accent))
                .Replace("__TRACK__", ToHexArgb(palette.BarEmpty))
                .Replace("__MUTED__", ToHex(palette.Muted))
                .Replace("__FG2__", ToHex(palette.RowValue))
                .Replace("__BTN__", ToHexArgb(palette.QuipBackground))
                .Replace("__BTN_HOVER__", ToHexArgb(palette.Bar))
                .Replace("__BORDER__", ToHexArgb(palette.Border))
                .Replace("__POPUP__", ToHex(BubbleTokens.Opaque(palette.Card)));
            return (ResourceDictionary)XamlReader.Parse(xaml);
        }

        private static Color ParseColor(string value, Color fallback)
        {
            try
            {
                if (!string.IsNullOrEmpty(value) && value.StartsWith("#", StringComparison.Ordinal))
                    return (Color)ColorConverter.ConvertFromString(value);
            }
            catch
            {
            }
            return fallback;
        }

        private static string ToHex(Color color)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}", color.R, color.G, color.B);
        }

        private static string ToHexArgb(Color color)
        {
            return string.Format("#{0:X2}{1:X2}{2:X2}{3:X2}", color.A, color.R, color.G, color.B);
        }
    }
}
