# SurfaceHost

Runs `LibreWpfSurfaceHost`, the host of the phone and browser heads, on the desktop without a window: it draws into a texture,
clicks combined shapes and round clips, and checks which element gets the click and what is drawn.

It prints `SURFACEHOST PASS ...` or `SURFACEHOST FAIL ...` for each check, then `SURFACEHOST ALL PASSED` or
`SURFACEHOST <n> FAILED`, and exits with the number of failed checks.

```bash
dotnet run --project tests/SurfaceHost -c Release
```
