import subprocess,sys,shlex,concurrent.futures
from pathlib import Path
core='esp32-2.0.17'
sdk=core+'/tools/sdk/esp32s3'
prefix='xtensa-esp32s3-elf/bin/xtensa-esp32s3-elf-'
def run(*args):
    subprocess.run(args,check=True)
flags={}
for line in Path(core+'/platform.txt').read_text().splitlines():
    if '.esp32s3=' in line:
        key,value=line.split('.esp32s3=',1)
        flags[key]=shlex.split(value.replace('{compiler.sdk.path}',sdk).replace('-DMBEDTLS_CONFIG_FILE="mbedtls/esp_config.h"', '-DMBEDTLS_CONFIG_FILE=\\"mbedtls/esp_config.h\\"'))
dirs=[core+'/'+d for d in ['cores/esp32','variants/esp32s3','libraries/BLE/src','libraries/Wire/src']]+['src']
defines='-Os -DF_CPU=240000000L -DARDUINO=10819 -DARDUINO_ESP32S3_DEV -DARDUINO_ARCH_ESP32 -DARDUINO_USB_MODE=1 -DARDUINO_USB_CDC_ON_BOOT=1 -DESP32 -DCORE_DEBUG_LEVEL=0'.split()
defines.append('-DARDUINO_BOARD="ESP32S3_DEV"')
defines+=['-I'+d for d in dirs+[sdk+'/dio_qspi/include']]
Path('out').mkdir(exist_ok=True)
def compile_one(f):
    ext=f.suffix[1:]
    o='out/'+f.parent.name+'_'+f.name+'.o'
    run(prefix+('g++' if ext=='cpp' else 'gcc'),*flags['compiler.cpreprocessor.flags'],*flags['compiler.'+ext+'.flags'],*defines,f,'-o',o)
    return o
with concurrent.futures.ThreadPoolExecutor(6) as pool:
    objects=list(pool.map(compile_one,sorted(f for d in dirs for f in Path(d).glob('*') if f.suffix in ['.c','.cpp','.S'])))
run(prefix+'ar','rcs','out/core.a',*objects)
run(prefix+'g++',*['-L'+sdk+'/'+d for d in ['lib','ld','dio_qspi']],*flags['compiler.c.elf.flags'],'-Wl,--start-group','out/core.a',*flags['compiler.c.elf.libs'],'-Wl,--end-group','-Wl,-EL','-o','out/app.elf')
esp=[sys.executable,'-m','esptool','--chip','esp32s3']
opts='--flash_mode dio --flash_freq 80m --flash_size 4MB'.split()
for name,elf in [('boot',sdk+'/bin/bootloader_dio_80m.elf'),('app','out/app.elf')]:
    run(*esp,'elf2image',*opts,'-o','out/'+name+'.bin',elf)
run(sys.executable,core+'/tools/gen_esp32part.py',core+'/tools/partitions/default.csv','out/part.bin')
assert Path('out/app.bin').stat().st_size<=0x140000
run(*esp,'merge_bin',*opts,'-o','MatrixGyro.bin','0x0','out/boot.bin','0x8000','out/part.bin','0xe000',core+'/tools/partitions/boot_app0.bin','0x10000','out/app.bin')
