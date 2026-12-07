using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using DeskDot.Core.Models;
using DataObject = System.Windows.DataObject;
using DragDrop = System.Windows.DragDrop;
using DragDropEffects = System.Windows.DragDropEffects;
using DragEventArgs = System.Windows.DragEventArgs;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using MouseEventArgs = System.Windows.Input.MouseEventArgs;
using Point = System.Windows.Point;
using WpfButton = System.Windows.Controls.Button;
using WpfButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using WpfListBoxItem = System.Windows.Controls.ListBoxItem;

namespace DeskDot.App.Views;

public partial class SettingsWindow : Window
{
    private readonly SettingsViewModel _viewModel;
    private Point? _moduleDragStartPoint;
    private ModuleSettingItemViewModel? _draggedModule;

    public SettingsWindow(SettingsViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
    }

    public void SyncFromSettings(AppSettings settings)
    {
        _viewModel.LoadFromSettings(settings);
    }

    private void OnWindowPreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (!_viewModel.IsCapturingHotkey)
        {
            if (e.Key == Key.Escape)
            {
                Close();
                e.Handled = true;
            }

            return;
        }

        e.Handled = true;
        Key actualKey = e.Key == Key.System ? e.SystemKey : e.Key;

        if (actualKey == Key.Escape)
        {
            _viewModel.IsCapturingHotkey = false;
            _viewModel.HotkeyStatusMessage = "Hotkey capture cancelled.";
            return;
        }

        uint vk = (uint)KeyInterop.VirtualKeyFromKey(actualKey);
        if (HotkeyBinding.IsModifierVirtualKey(vk))
        {
            return;
        }

        ModifierKeys wpfModifiers = Keyboard.Modifiers;
        HotkeyModifiers modifiers = HotkeyModifiers.None;
        if (wpfModifiers.HasFlag(ModifierKeys.Control))
        {
            modifiers |= HotkeyModifiers.Control;
        }

        if (wpfModifiers.HasFlag(ModifierKeys.Alt))
        {
            modifiers |= HotkeyModifiers.Alt;
        }

        if (wpfModifiers.HasFlag(ModifierKeys.Shift))
        {
            modifiers |= HotkeyModifiers.Shift;
        }

        if (wpfModifiers.HasFlag(ModifierKeys.Windows))
        {
            modifiers |= HotkeyModifiers.Windows;
        }

        _ = _viewModel.ApplyCapturedHotkeyAsync(new HotkeyBinding(modifiers, vk));
    }

    private void OnModuleItemPreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (IsInteractiveChild(e.OriginalSource as DependencyObject))
        {
            _moduleDragStartPoint = null;
            _draggedModule = null;
            return;
        }

        if (sender is WpfListBoxItem { DataContext: ModuleSettingItemViewModel item })
        {
            _moduleDragStartPoint = e.GetPosition(null);
            _draggedModule = item;
        }
    }

    private void OnModuleItemPreviewMouseMove(object sender, MouseEventArgs e)
    {
        if (e.LeftButton != MouseButtonState.Pressed ||
            _moduleDragStartPoint is not Point start ||
            _draggedModule is null ||
            sender is not WpfListBoxItem itemContainer)
        {
            return;
        }

        Point current = e.GetPosition(null);
        if (Math.Abs(current.X - start.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(current.Y - start.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        ModuleSettingItemViewModel dragging = _draggedModule;
        _moduleDragStartPoint = null;
        _draggedModule = null;

        DataObject data = new(typeof(ModuleSettingItemViewModel), dragging);
        DragDrop.DoDragDrop(itemContainer, data, DragDropEffects.Move);
    }

    private void OnModuleItemDragOver(object sender, DragEventArgs e)
    {
        e.Effects = e.Data.GetDataPresent(typeof(ModuleSettingItemViewModel))
            ? DragDropEffects.Move
            : DragDropEffects.None;
        e.Handled = true;
    }

    private void OnModuleItemDrop(object sender, DragEventArgs e)
    {
        if (!e.Data.GetDataPresent(typeof(ModuleSettingItemViewModel)) ||
            e.Data.GetData(typeof(ModuleSettingItemViewModel)) is not ModuleSettingItemViewModel source ||
            sender is not WpfListBoxItem { DataContext: ModuleSettingItemViewModel target })
        {
            return;
        }

        _viewModel.MoveModule(source, target);
        e.Handled = true;
    }

    private static bool IsInteractiveChild(DependencyObject? origin)
    {
        DependencyObject? current = origin;
        while (current is not null)
        {
            if (current is WpfButtonBase or WpfButton)
            {
                return true;
            }

            if (current is WpfListBoxItem)
            {
                return false;
            }

            current = current is Visual or System.Windows.Media.Media3D.Visual3D
                ? VisualTreeHelper.GetParent(current)
                : LogicalTreeHelper.GetParent(current);
        }

        return false;
    }
}
