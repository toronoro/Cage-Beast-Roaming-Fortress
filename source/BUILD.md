# Build [Meito Client] Cage Beast - Roaming Fortress 0.4.29 for MeitouClient 0.26.2 (Windows x64)

Use Python 3.12+ and the .NET 11.0.100 SDK with the 0.26.2 win-x64 engine release. No network is required.

    python rebuild.py --code-only --sdk <dotnet-sdk-root> --release <meitou-release-directory> --out <empty-output-directory>

The build verifies the DLL, FCS database and manifest. The release supplies the saddle mesh, textures and inventory icon; code-only does not generate art.
