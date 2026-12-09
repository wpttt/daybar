p = 'src/DayBar/Views/MainWindow.cs'
s = open(p, encoding='utf-8').read()
needle = 'RowDebug'
lines = [l for l in s.split('\n') if needle not in l]
print('removed', s.count('\n') - len(lines) + 1)
open(p, 'w', encoding='utf-8').write('\n'.join(lines))