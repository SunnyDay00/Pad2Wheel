#include <Arduino.h>
#include <Wire.h>
#include <BLEDevice.h>
#include <BLEServer.h>
#include <BLE2902.h>
#include <atomic>

constexpr char SERVICE[]="c8440200-8bed-4a25-a955-7c5d82553f12";
constexpr char DATA[]="c8440201-8bed-4a25-a955-7c5d82553f12";
uint8_t addr;
bool readBytes(uint8_t reg,uint8_t *buf,uint8_t len){
  Wire.beginTransmission(addr);
  Wire.write(reg);
  if(Wire.endTransmission(false) || Wire.requestFrom(addr,len)!=len) return false;
  while(len--) *buf++=Wire.read();
  return true;
}
bool setReg(uint8_t reg,uint8_t value){
  Wire.beginTransmission(addr);
  Wire.write(reg);
  Wire.write(value);
  return Wire.endTransmission()==0;
}
bool initGyro(){
  uint8_t id=0;
  for(addr=0x6a;addr<=0x6b;addr++)
    if(readBytes(0,&id,1)&&id==5) break;
  if(addr>0x6b || !setReg(0x60,0xb0)) return false;
  delay(100);
  // CTRL1 increment, CTRL3 +/-512 dps @112.1 Hz, CTRL7 gyro only
  if(!setReg(8,0)||!setReg(2,0x40)||!setReg(4,0x56)||!setReg(8,2)) return false;
  delay(200);
  uint8_t cfg;
  return readBytes(4,&cfg,1)&&cfg==0x56&&readBytes(8,&cfg,1)&&(cfg&2);
}
void waitGyro(){
  while(!initGyro()){
    Serial.println("QMI8658 init failed");
    delay(1000);
  }
}
std::atomic<bool> connected{false},restartAdv{false};
struct Callbacks: BLEServerCallbacks {
  void onConnect(BLEServer*) override {connected=true;}
  void onDisconnect(BLEServer*) override {connected=false; restartAdv=true;}
};
BLECharacteristic *dataChar;

// USB CDC is a byte stream. Frame the original little-endian BLE payload with
// a versioned sync word and CRC-16/CCITT-FALSE so readers can join mid-stream.
uint16_t frameCRC(const uint8_t *data, size_t length){
  uint16_t crc=0xffff;
  while(length--){
    crc^=uint16_t(*data++)<<8;
    for(int bit=0;bit<8;bit++)
      crc=(crc&0x8000) ? (crc<<1)^0x1021 : crc<<1;
  }
  return crc;
}

void setup(){
  Serial.begin(115200);
  Serial.setTxTimeoutMs(1);
  Wire.begin(11,12,400000);
  delay(150);
  waitGyro();
  BLEDevice::init("MatrixGyro");
  auto server=BLEDevice::createServer();
  server->setCallbacks(new Callbacks);
  auto service=server->createService(SERVICE);
  dataChar=service->createCharacteristic(DATA,BLECharacteristic::PROPERTY_NOTIFY);
  dataChar->addDescriptor(new BLE2902());
  service->start();
  auto adv=BLEDevice::getAdvertising();
  adv->addServiceUUID(SERVICE);
  adv->setScanResponse(true);
  adv->start();
}
void loop(){
  static uint32_t last=0,seq=0;
  static uint32_t disconnectedAt=0;
  static bool advertisingPending=false;
  uint32_t now=millis();
  if(restartAdv.exchange(false)){
    disconnectedAt=now;
    advertisingPending=true;
  }
  if(advertisingPending && now-disconnectedAt>=250){
    advertisingPending=false;
    if(!connected) BLEDevice::startAdvertising();
  }
  if(now-last<20){delay(1);return;}
  last=now;
  uint8_t packet[20]={'M','G','Y','1'};
  uint8_t *frame=packet+4;
  const bool ble=connected.load();
  const bool usb=Serial && Serial.availableForWrite()>=int(sizeof(packet));
  if(!ble && !usb)return;
  if(!readBytes(0x3b,frame+8,6)){delay(100);waitGyro();return;}
  memcpy(frame,&seq,4);
  memcpy(frame+4,&now,4);
  ++seq;
  if(usb){
    const uint16_t crc=frameCRC(frame,14);
    memcpy(packet+18,&crc,2);
    Serial.write(packet,sizeof(packet));
  }
  if(ble){
    dataChar->setValue(frame,14);
    dataChar->notify();
  }
}
