import { readFile, writeFile } from 'node:fs/promises'
import openapiTS, { astToString } from 'openapi-typescript'

const schema = new URL('../../../contracts/m1.openapi.json', import.meta.url)
const target = new URL('../src/api.generated.ts', import.meta.url)
const text = await readFile(schema, 'utf8')
const spec = JSON.parse(text)
function forbidExternalRefs(v) {
  if (v === null || typeof v !== 'object') return
  for (const [k, value] of Object.entries(v)) {
    if (k === '$ref' && (typeof value !== 'string' || !value.startsWith('#/'))) {
      throw new Error('OpenAPI types must be generated without remote references')
    }
    forbidExternalRefs(value)
  }
}
forbidExternalRefs(spec)
const content = '// Generated from contracts/m1.openapi.json; do not edit manually.\n' +
  astToString(await openapiTS(spec, { alphabetize: true }))
if (process.argv.includes('--check')) {
  if ((await readFile(target, 'utf8')).replace(/\r\n/g, '\n') !== content.replace(/\r\n/g, '\n')) {
    throw new Error('M1 API types drifted. Run npm run types:gen and review the interface changes.')
  }
} else {
  await writeFile(target, content.replace(/\r\n/g, '\n'), 'utf8')
}
