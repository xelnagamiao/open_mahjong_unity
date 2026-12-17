import { readFileSync } from 'node:fs'
import { join } from 'node:path'
import rules from '../../shared/riichiKansai.json' with { type: 'json' }

// Keep the table pack's paths, highlights and transparent background. Only ink changes.
export function kansaiTilesPlugin() {
  const faces = new Map()
  return {
    name: 'kansai-tiles',
    configResolved(config) {
      for (const id of Object.keys(rules.tiles)) {
        const source = readFileSync(join(config.publicDir, 'game2d-assets/textures/riichi-mahjong-tiles/Regular', id + '.svg'), 'utf8')
        for (const [offset, ink] of [[7000, '#0876ec'], [8000, '#d79309']]) {
          const svg = source.replace(/(fill|stroke):#(?!ffffff)[0-9a-f]{6}/gi, '$1:' + ink)
          faces.set('game2d-assets/textures/kansai/' + (offset + Number(id)) + '.svg', svg)
        }
      }
    },
    configureServer(server) {
      server.middlewares.use((req, res, next) => {
        const svg = faces.get(req.url.split('?')[0].slice(1))
        if (!svg) return next()
        res.setHeader('Content-Type', 'image/svg+xml')
        res.end(svg)
      })
    },
    generateBundle() {
      for (const [fileName, source] of faces) this.emitFile({ type: 'asset', fileName, source })
    },
  }
}
