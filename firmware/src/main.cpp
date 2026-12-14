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
void setup(){
  Serial.begin(115200);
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
  if(restartAdv.exchange(false)){
    delay(250);
    if(!connected) BLEDevice::startAdvertising();
  }
  uint32_t now=millis();
  if(!connected || now-last<20){delay(1);return;}
  last=now;
  uint8_t frame[14];
  if(!readBytes(0x3b,frame+8,6)){delay(100);waitGyro();return;}
  memcpy(frame,&seq,4);
  memcpy(frame+4,&now,4);
  ++seq;
  dataChar->setValue(frame,sizeof(frame));
  dataChar->notify();
}
