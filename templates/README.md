# Project templates

[MikoRazorApp](MikoRazorApp/) supplies the `miko-razor` starter. [MikoMultiplatformApp](MikoMultiplatformApp/) supplies `miko-multiplatform`, which shares Razor UI across platform projects. Both support the blank, tabs, sidemenu, list and full layouts.

With the templates installed, create a tabbed Razor app or inspect the available platform options.

```bash
dotnet new miko-razor --layout=tabs -o MyApp
dotnet new miko-multiplatform --help
```

To package local template changes, run `dotnet pack templates/Miko.Templates.csproj` from the repository root. See the [development guide](../DEVELOPMENT.md) for end-to-end template checks.
