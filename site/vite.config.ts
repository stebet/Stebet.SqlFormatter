import { defineConfig } from 'vite';

export default defineConfig({
  // .NET fingerprints the runtime and its assemblies as one unit.
  publicDir: '../artifacts/wasm/wwwroot',
  build: { assetsInlineLimit: 0 },
});
