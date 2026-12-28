"""Read-only LevelDB inspection; export only Vocabgo question-related values.

Uses the public Google LevelDB table/log and Snappy formats. Does not open a
database engine, acquire a database lock, copy a profile, or read cookie files.
Historical versions may survive compaction: results are evidence, not live state.
"""
from pathlib import Path
import json
import struct

ORIGIN = b'https://app.vocabgo.com'
ROOT = Path(__file__).resolve().parents[1]


def varint(data, pos):
    value = 0
    for shift in range(0, 70, 7):
        b = data[pos]; pos += 1
        value |= (b & 127) << shift
        if b < 128:
            return value, pos
    raise ValueError('invalid varint')


def snappy(data):
    length, p = varint(data, 0)
    if length > 64 * 1024 * 1024:
        raise ValueError('block too large')
    out = bytearray()
    while p < len(data):
        tag = data[p]; p += 1
        kind = tag & 3
        if kind == 0:
            n = tag >> 2
            if n >= 60:
                width = n - 59
                n = int.from_bytes(data[p:p+width], 'little'); p += width
            n += 1
            out.extend(data[p:p+n]); p += n
        else:
            if kind == 1:
                n = 4 + ((tag >> 2) & 7)
                offset = ((tag & 224) << 3) | data[p]; p += 1
            else:
                n = 1 + (tag >> 2)
                width = 2 if kind == 2 else 4
                offset = int.from_bytes(data[p:p+width], 'little'); p += width
            if not 0 < offset <= len(out):
                raise ValueError('invalid snappy offset')
            for _ in range(n):
                out.append(out[-offset])
        if len(out) > length:
            raise ValueError('snappy overflow')
    if len(out) != length:
        raise ValueError('snappy length mismatch')
    return bytes(out)


def block_entries(data):
    count = struct.unpack_from('<I', data, len(data)-4)[0]
    end = len(data) - 4 - 4 * count
    if end < 0:
        raise ValueError('invalid restart array')
    p = 0; previous = b''
    while p < end:
        shared, p = varint(data, p)
        unshared, p = varint(data, p)
        size, p = varint(data, p)
        if shared > len(previous) or p + unshared + size > end:
            raise ValueError('invalid block entry')
        key = previous[:shared] + data[p:p+unshared]; p += unshared
        value = data[p:p+size]; p += size
        yield key, value
        previous = key


def table_records(data):
    if data[-8:] != bytes.fromhex('57fb808b247547db'):
        raise ValueError('unsupported table magic')
    p = len(data)-48
    _, p = varint(data, p); _, p = varint(data, p)
    offset, p = varint(data, p); size, p = varint(data, p)

    def block(offset, size):
        payload = data[offset:offset+size]
        compression = data[offset+size]
        if compression == 0:
            return payload
        if compression == 1:
            return snappy(payload)
        raise ValueError('unsupported block compression')

    for _, handle in block_entries(block(offset, size)):
        start, p = varint(handle, 0); size, p = varint(handle, p)
        for key, value in block_entries(block(start, size)):
            sequence_type = int.from_bytes(key[-8:], 'little')
            yield key[:-8], value, sequence_type >> 8, sequence_type & 255


def log_records(data):
    fragments = bytearray()
    for start in range(0, len(data), 32768):
        p = start; end = min(start+32768, len(data))
        while p+7 <= end:
            size = int.from_bytes(data[p+4:p+6], 'little'); kind = data[p+6]
            p += 7
            if kind == 0:
                break
            if p+size > end:
                break  # live file may end in an unfinished physical record
            payload = data[p:p+size]; p += size
            if kind in (1, 2): fragments = bytearray(payload)
            elif kind in (3, 4): fragments.extend(payload)
            else: raise ValueError('unknown log record type')
            if kind not in (1, 4): continue
            batch = bytes(fragments)
            if len(batch) < 12: continue
            sequence, count = struct.unpack_from('<QI', batch)
            pos = 12
            for i in range(count):
                op = batch[pos]; pos += 1
                n, pos = varint(batch, pos)
                key = batch[pos:pos+n]; pos += n
                value = b''
                if op == 1:
                    n, pos = varint(batch, pos)
                    value = batch[pos:pos+n]; pos += n
                elif op != 0: raise ValueError('unknown batch operation')
                yield key, value, sequence+i, op


def read_store(folder):
    entries = []; issues = []
    for path in sorted(folder.iterdir()):
        if path.suffix not in ('.log', '.ldb', '.sst') or not path.stem.isdigit():
            continue
        try:
            data = path.read_bytes()
            parser = log_records if path.suffix == '.log' else table_records
            for key, value, seq, op in parser(data):
                entries.append((key, value, seq, op, path.name))
        except (OSError, ValueError, IndexError, struct.error) as error:
            issues.append({'file': path.name, 'error': type(error).__name__})
    return entries, issues


def decode_chromium(data):
    if data[:1] == b'\x01': return data[1:].decode('latin1')
    if data[:1] == b'\x00': return data[1:].decode('utf-16le')
    raise ValueError('unknown chromium string encoding')


