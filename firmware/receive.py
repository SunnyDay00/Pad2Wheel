import argparse, asyncio, csv, struct, time
from contextlib import nullcontext

DATA = 'c8440201-8bed-4a25-a955-7c5d82553f12'

def decode(packet):
    seq, ms, x, y, z = struct.unpack('<IIhhh', packet)
    return seq, ms, x/64, y/64, z/64

class Display:
    def __init__(self, file):
        self.file = file
        self.start = self.last = time.monotonic()
        self.rate = self.n = self.show = 0

    def notify(self, sender, packet):
        if len(packet) != 14:
            return
        row = decode(packet)
        seq, ms, x, y, z = row
        self.last = now = time.monotonic()
        self.n += 1
        if self.file:
            csv.writer(self.file).writerow([time.time(), *row])
        if now-self.start >= 1:
            self.rate = self.n/(now-self.start)
            self.start, self.n = now, 0
            if self.file:
                self.file.flush()
        if now-self.show >= 0.1:
            print(f'\r#{seq} {ms} ms  X={x:+8.2f} Y={y:+8.2f} Z={z:+8.2f} °/s   RX {self.rate:.1f} Hz    ', end='', flush=True)
            self.show = now

async def listen(file):
    from bleak import BleakClient, BleakScanner
    while True:
        try:
            print('\n正在搜索 MatrixGyro…')
            device = await BleakScanner.find_device_by_name('MatrixGyro', timeout=8)
            if device:
                async with BleakClient(device) as client:
                    display = Display(file)
                    await client.start_notify(DATA, display.notify)
                    while client.is_connected and time.monotonic()-display.last < 4:
                        await asyncio.sleep(0.3)
                    print('\n连接中断或数据超时，将重新搜索')
        except Exception as exc:
            print('\n连接异常，将重试', exc)
        await asyncio.sleep(2)

if __name__ == '__main__':
    parser = argparse.ArgumentParser()
    parser.add_argument('--csv')
    parser.add_argument('--test', action='store_true')
    args = parser.parse_args()
    with open(args.csv,'x',newline='',encoding='utf-8') if args.csv else nullcontext() as f:
        if f:
            csv.writer(f).writerow(['unix_s','seq','board_ms','X_dps','Y_dps','Z_dps'])
        if args.test:
            p = bytes.fromhex('01000000 e8030000 4000 80ff 0080')
            assert decode(p) == (1,1000,1,-2,-512)
            d = Display(f)
            d.notify(None,p[:-1])
            assert d.n == 0
            d.notify(None,p)
            assert d.n == 1
            print('\nPASS (模拟数据)')
        else:
            try:
                asyncio.run(listen(f))
            except KeyboardInterrupt:
                print()
