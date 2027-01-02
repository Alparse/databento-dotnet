# Sample DBN files

These files are copied unmodified from the `tests/data` directory of the official
[databento/dbn](https://github.com/databento/dbn) repository (tag `v0.68.0`).
They are Databento's own reference files. Each holds a few records of one schema,
written by DBN version 1, 2 or 3, plain or Zstandard-compressed.

License: Apache License 2.0, Copyright 2023 Databento, Inc.

`expected.txt` is not from that repository. It is what this package decoded from the
files on Windows x64, and the package check compares every platform against it.
Regenerate it with `build/package-check.sh --write-expected` after a deliberate change.
