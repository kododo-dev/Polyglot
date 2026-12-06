import { defineWay } from '@kododo-dev/way-shell'
import App from './App.tsx'
import { translations } from './i18n.ts'

// The module Way.Shell loads (built by `npm run build` into dist/way.js), once for each of Polyglot's pages.
export default defineWay({ App, translations })
