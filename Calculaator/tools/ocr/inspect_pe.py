"""Read PE32+ import tables without loading DLLs or external dependencies."""
import json
import struct
import sys
from pathlib import Path


def inspect(path):
    data = Path(path).read_bytes()
    u16 = lambda p: struct.unpack_from('<H', data, p)[0]
    u32 = lambda p: struct.unpack_from('<I', data, p)[0]
    pe = u32(0x3c)
    if data[pe:pe+4] != b'PE\0\0' or u16(pe+24) != 0x20b:
        raise ValueError(f'Not PE32+: {path}')
    sections = []
    p = pe + 24 + u16(pe+20)
    for i in range(u16(pe+6)):
        s = p + i*40
        sections.append((u32(s+12), max(u32(s+8), u32(s+16)), u32(s+20)))
    def offset(rva):
        for start, length, raw in sections:
            if start <= rva < start+length:
                return raw + rva-start
        raise ValueError('Invalid PE RVA')
    imports = []
    rva = u32(pe+24+112+8)
    if rva:
        p = offset(rva)
        while any(data[p:p+20]):
            name = offset(u32(p+12))
            imports.append(data[name:data.index(0, name)].decode('ascii'))
            p += 20
    return {'file': Path(path).name, 'machine': 'AMD64' if u16(pe+4) == 0x8664 else hex(u16(pe+4)), 'imports': imports}


if __name__ == '__main__':
    print(json.dumps([inspect(p) for p in sys.argv[1:]], indent=2))
