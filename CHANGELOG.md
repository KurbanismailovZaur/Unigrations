# Changelog

## 1.0.0 — 2026-12-22

- Generate direct calls to versioned JSON migrations with compile-time diagnostics UNI001–UNI005.
- Read, upgrade and write root JSON objects with generated System.Text.Json metadata.
- Detect future versions and reject invalid version markers.
- Include Unity Play Mode tests and standalone checks for generator diagnostics and serialization without the default reflection resolver.
