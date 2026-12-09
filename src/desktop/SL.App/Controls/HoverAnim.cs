// SalmonLauncher (SL) — a Minecraft Java edition launcher
// Copyright (C) 2026 Hugo Mou
//
// This program is free software: you can redistribute it and/or modify it under
// the terms of the GNU General Public License as published by the Free Software
// Foundation, either version 3 of the License, or (at your option) any later version.
//
// This program is distributed in the hope that it will be useful, but WITHOUT ANY
// WARRANTY; without even the implied warranty of MERCHANTABILITY or FITNESS FOR A
// PARTICULAR PURPOSE. See the GNU General Public License for more details.
//
// You should have received a copy of the GNU General Public License along with
// this program. If not, see <https://www.gnu.org/licenses/>.
//
// SPDX-License-Identifier: GPL-3.0-or-later
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;

namespace SL.App.Controls;

/// <summary>
/// PCL 手感的卡片动效：悬停轻微放大、按下轻微缩小，用 ScaleTransform + 缓动动画补间。
/// 用法：在任意元素上加 <c>controls:HoverAnim.Enabled="True"</c>。
/// 「界面动效」关闭后不缩放，只保留静态外观。
/// </summary>
public static class HoverAnim
{
    /// <summary>悬停缩放比例（默认 1.018）。</summary>
    public static readonly DependencyProperty HoverScaleProperty = DependencyProperty.RegisterAttached(
        "HoverScale", typeof(double), typeof(HoverAnim), new PropertyMetadata(1.018));

    /// <summary>按下缩放比例（默认 0.987）。</summary>
    public static readonly DependencyProperty PressScaleProperty = DependencyProperty.RegisterAttached(
        "PressScale", typeof(double), typeof(HoverAnim), new PropertyMetadata(0.987));

    /// <summary>是否启用动效。</summary>
    public static readonly DependencyProperty EnabledProperty = DependencyProperty.RegisterAttached(
        "Enabled", typeof(bool), typeof(HoverAnim), new PropertyMetadata(false, OnEnabledChanged));

    public static void SetHoverScale(DependencyObject element, double value)
        => element.SetValue(HoverScaleProperty, value);

    public static double GetHoverScale(DependencyObject element)
        => (double)element.GetValue(HoverScaleProperty);

    public static void SetPressScale(DependencyObject element, double value)
        => element.SetValue(PressScaleProperty, value);

    public static double GetPressScale(DependencyObject element)
        => (double)element.GetValue(PressScaleProperty);

    public static void SetEnabled(DependencyObject element, bool value)
        => element.SetValue(EnabledProperty, value);

    public static bool GetEnabled(DependencyObject element)
        => (bool)element.GetValue(EnabledProperty);

    private static void OnEnabledChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement element)
            return;

        if (e.NewValue is true)
            Attach(element);
        else
            Detach(element);
    }

    private static void Attach(FrameworkElement element)
    {
        element.PointerEntered -= OnPointerEntered;
        element.PointerExited -= OnPointerExited;
        element.PointerPressed -= OnPointerPressed;
        element.PointerReleased -= OnPointerReleased;
        element.PointerCanceled -= OnPointerExited;
        element.PointerCaptureLost -= OnPointerExited;
        element.Loaded -= OnLoaded;

        element.PointerEntered += OnPointerEntered;
        element.PointerExited += OnPointerExited;
        element.PointerPressed += OnPointerPressed;
        element.PointerReleased += OnPointerReleased;
        element.PointerCanceled += OnPointerExited;
        element.PointerCaptureLost += OnPointerExited;
        element.Loaded += OnLoaded;

        if (element.IsLoaded)
            Prepare(element);
    }

    private static void Detach(FrameworkElement element)
    {
        element.PointerEntered -= OnPointerEntered;
        element.PointerExited -= OnPointerExited;
        element.PointerPressed -= OnPointerPressed;
        element.PointerReleased -= OnPointerReleased;
        element.PointerCanceled -= OnPointerExited;
        element.PointerCaptureLost -= OnPointerExited;
        element.Loaded -= OnLoaded;

        if (element.RenderTransform is ScaleTransform scale)
        {
            scale.ScaleX = 1;
            scale.ScaleY = 1;
        }
    }

    private static bool AnimationEnabled()
    {
        try
        {
            return Infrastructure.AppServices.Settings?.Current?.EnableCardAnimation ?? true;
        }
        catch
        {
            return true;
        }
    }

    private static void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            Prepare(element);
    }

    private static ScaleTransform? Prepare(FrameworkElement element)
    {
        // 以自身中心为缩放锚点，避免从左上角撑开
        if (element.RenderTransform is not ScaleTransform scale)
        {
            scale = new ScaleTransform { ScaleX = 1, ScaleY = 1, CenterX = 0, CenterY = 0 };
            element.RenderTransform = scale;
        }

        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        return scale;
    }

    private static void OnPointerEntered(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            ApplyScale(element, GetHoverScale(element));
    }

    private static void OnPointerExited(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            ApplyScale(element, 1.0);
    }

    private static void OnPointerPressed(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            ApplyScale(element, GetPressScale(element));
    }

    private static void OnPointerReleased(object sender, PointerRoutedEventArgs e)
    {
        if (sender is FrameworkElement element)
            ApplyScale(element, GetHoverScale(element));
    }

    private static void ApplyScale(FrameworkElement element, double factor)
    {
        if (!AnimationEnabled())
            return;

        try
        {
            var scale = Prepare(element);
            if (scale is null)
                return;

            var easing = new CubicEase { EasingMode = EasingMode.EaseOut };

            var animX = new DoubleAnimation
            {
                To = factor,
                Duration = new Duration(TimeSpan.FromMilliseconds(140)),
                EasingFunction = easing,
                EnableDependentAnimation = true,
            };
            var animY = new DoubleAnimation
            {
                To = factor,
                Duration = new Duration(TimeSpan.FromMilliseconds(140)),
                EasingFunction = easing,
                EnableDependentAnimation = true,
            };

            Storyboard.SetTarget(animX, scale);
            Storyboard.SetTargetProperty(animX, "ScaleX");
            Storyboard.SetTarget(animY, scale);
            Storyboard.SetTargetProperty(animY, "ScaleY");

            var storyboard = new Storyboard();
            storyboard.Children.Add(animX);
            storyboard.Children.Add(animY);
            storyboard.Begin();
        }
        catch
        {
            // 动画失败不影响交互
        }
    }
}