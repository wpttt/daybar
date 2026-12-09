import io, sys
p = sys.argv[1]
start_marker = sys.argv[2]
end_marker = sys.argv[3]
s = io.open(p, encoding='utf-8-sig').read()
try:
    start = s.index(start_marker)
    end = s.index(end_marker, start)
except ValueError as e:
    print('marker not found', e)
    sys.exit(1)
s = s[:start] + s[end:]
io.open(p, 'w', encoding='utf-8').write(s)
print('removed chars', end - start)