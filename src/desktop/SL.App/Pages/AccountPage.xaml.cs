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
using Microsoft.UI.Xaml.Controls;
using SL.App.Account;

namespace SL.App.Pages;

/// <summary>Account page: Microsoft premium login, offline accounts, account list switching and removal.</summary>
public sealed partial class AccountPage : Page
{
    private readonly AccountVM _account = new();

    public AccountPage()
    {
        InitializeComponent();
        AccountRoot.DataContext = _account;
    }
}
