import { build } from 'esbuild';
import { mkdir, copyFile } from 'node:fs/promises';
const destination = new URL('../../02_仿真仪器源码/Host/wwwroot/', import.meta.url);
await mkdir(destination, { recursive: true });
await build({
  entryPoints: ['02_仿真仪器源码/Frontend/main.ts'],
  bundle: true,
  format: 'esm',
  outfile: '02_仿真仪器源码/Host/wwwroot/app.js',
  sourcemap: true,
  target: 'es2022',
});
for (const name of ['index.html', 'style.css']) {
  await copyFile(new URL(`../../02_仿真仪器源码/Frontend/${name}`, import.meta.url), new URL(name, destination));
}
console.log('Frontend built -> 02_仿真仪器源码/Host/wwwroot (all assets local)');
