import { readFileSync } from 'node:fs'
import { inflateRawSync } from 'node:zlib'

// Read the main Word XML from the ZIP directory without relying on a local Office installation.
export function readRulebookWord(doc) {
  const zip = readFileSync(new URL('../public' + doc.url, import.meta.url))
  const end = zip.lastIndexOf(Buffer.from('504b0506', 'hex'))
  if (end < 0) throw new Error('Invalid DOCX: ' + doc.url)
  let offset = zip.readUInt32LE(end + 16)
  while (offset < end && zip.readUInt32LE(offset) === 0x02014b50) {
    const length = zip.readUInt16LE(offset + 28)
    const name = zip.toString('utf8', offset + 46, offset + 46 + length)
    if (name === 'word/document.xml') {
      const header = zip.readUInt32LE(offset + 42)
      const start = header + 30 + zip.readUInt16LE(header + 26) + zip.readUInt16LE(header + 28)
      const bytes = zip.subarray(start, start + zip.readUInt32LE(offset + 20))
      const xml = (zip.readUInt16LE(offset + 10) === 8 ? inflateRawSync(bytes) : bytes).toString()
      return { xml, text: xml.replace(/<[^>]*>/g, '') }
    }
    offset += 46 + length + zip.readUInt16LE(offset + 30) + zip.readUInt16LE(offset + 32)
  }
  throw new Error('Missing word/document.xml: ' + doc.url)
}
