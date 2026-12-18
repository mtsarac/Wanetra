import { writeFileSync } from 'node:fs'
import openapiTS, { COMMENT_HEADER, astToString } from 'openapi-typescript'

const spec = new URL('../../openapi/v1.json', import.meta.url)
const output = new URL('../src/lib/api-schema.ts', import.meta.url)

writeFileSync(output, COMMENT_HEADER + astToString(await openapiTS(spec)))
