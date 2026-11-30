global using System;
global using System.Collections.Generic;
global using System.IO;
global using System.IO.Compression;
global using System.Linq;
global using System.Numerics;
global using System.Reflection;
global using System.Text;
global using System.Text.Json;
global using System.Text.RegularExpressions;
global using System.Threading;
global using System.Threading.Tasks;

global using Dalamud.Bindings.ImGui;
global using Dalamud.Game;
global using Dalamud.Game.Addon.Lifecycle;
global using Dalamud.Game.Addon.Lifecycle.AddonArgTypes;
global using Dalamud.Game.Command;
global using Dalamud.Game.Player;
global using Dalamud.Interface;
global using Dalamud.Interface.ManagedFontAtlas;
global using Dalamud.Interface.Textures;
global using Dalamud.Interface.Utility;
global using Dalamud.Interface.Windowing;
global using Dalamud.IoC;
global using Dalamud.Memory;
global using Dalamud.Plugin;
global using Dalamud.Plugin.Services;

global using FFXIVClientStructs.FFXIV.Component.GUI;

global using Lumina.Excel;
global using Lumina.Excel.Sheets;
global using Lumina.Text.ReadOnly;

global using Sinophone;
global using Sinophone.Data;
global using Sinophone.Fonts;
#if SINOPHONE_TESTING
global using Sinophone.Diagnostics;
#endif
global using Sinophone.Handlers;
global using Sinophone.Localization;
global using Sinophone.NativeUi;
global using Sinophone.UI;
