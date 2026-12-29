// Validate the Node runtime before importing renderer-specific dependencies.
// Preserve the worker's existing command-line argument and stdio protocol.
import { pathToFileURL } from 'node:url';

const major = Number(process.versions.node.split('.')[0]);
if (major < 24) {
  console.error(`Superluminal requires Node.js 24 or newer; found ${process.version}. Restart from the VS Code terminal after selecting Node 24+.`);
  process.exit(1);
}

const worker = process.argv[2];
if (!worker) {
  console.error('Superluminal renderer worker path is missing.');
  process.exit(1);
}
process.argv.splice(1, 1);
await import(pathToFileURL(worker).href);
