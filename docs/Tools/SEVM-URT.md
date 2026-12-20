# SEVM-URT

The Universal PC Runtime is an example runtime for SEVM that provide most of POSIX function and features.

This Runtime aims on being cross-platform compatible:

# Tier-1 Platforms

- Windows x86, x64, arm64
- Linux x86, x64, arm32, arm64
- macOS x64, arm64

# Tier-2 Platforms

Only implement after Tier-1 is done

- Android x64, arm32, arm64

# Tier-3 Platforms

Hard to verify as require devices and macOS devices to build and verify.

- iOS, iPadOS, etc.

# Features

- POSIX features, include but not limit to:
    - IO
    - Threading
    - Runtime Information
    - Networking
- Limited Core .Net Standard 2.1 features:
    - Collections
    - Regex
    - `System`
    - `System.Collection`
    - `System.Collections.Generic`
    - `System.Threading.Tasks`
    - `System.Net.Http`
    - `System.Diagnostics`
    - `System.IO`
    - `System.Buffers`
    - `System.Text`
- GUI features
    - Uses `OpenRTS.Net.UI` which supports XAML as GUI framework which is cross-platform.