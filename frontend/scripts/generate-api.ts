import { existsSync, readFileSync, writeFileSync } from 'node:fs'
import openapiTS, { COMMENT_HEADER, astToString } from 'openapi-typescript'

const spec = new URL('../../openapi/v1.json', import.meta.url)
const output = new URL('../src/lib/api-schema.ts', import.meta.url)
const generated = COMMENT_HEADER + astToString(await openapiTS(spec))

if (process.argv.includes('--check')) {
  const current = existsSync(output) ? readFileSync(output, 'utf8') : null
  if (current !== generated) {
    console.error('api-schema.ts is missing or out of date. Run bun run generate:api and commit the result.')
    process.exit(1)
  }
} else {
  writeFileSync(output, generated)
}
