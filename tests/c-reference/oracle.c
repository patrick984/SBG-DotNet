#include <stdio.h>
#include <stdlib.h>
#include <string.h>
#include <stdint.h>
#include <crc/sbgCrc.h>
#include <streamBuffer/sbgStreamBuffer.h>
#include <logs/sbgEComLogImu.h>
#include <logs/sbgEComLogStatus.h>
#include <logs/sbgEComLogMag.h>
#include <logs/sbgEComLogEkf.h>
#include <logs/sbgEComLogEkfRotAccel.h>
#include <logs/sbgEComLogDepth.h>
#include <logs/sbgEComLogDvl.h>
#include <logs/sbgEComLogEvent.h>
#include <logs/sbgEComLogOdometer.h>
#include <logs/sbgEComLogDiag.h>
#include <logs/sbgEComLogSessionInfo.h>
#include <logs/sbgEComLogVibMon.h>
#include <logs/sbgEComLogVelocity.h>

/* Upstream parsers log rejected frames through the platform layer; the oracle reports failure by exit code instead. */
SBG_COMMON_LIB_API void sbgPlatformDebugLogMsg(const char *pFileName, const char *pFunctionName, uint32_t line, const char *pCategory, SbgDebugLogType logType, SbgErrorCode errorCode, const char *pFormat, ...) {
    (void)pFileName; (void)pFunctionName; (void)line; (void)pCategory; (void)logType; (void)errorCode; (void)pFormat;
}

static size_t hex_decode(const char *text, uint8_t *data) {
    size_t n = strlen(text) / 2;
    for (size_t i=0; i<n; i++) { unsigned v; sscanf(text + i*2, "%2x", &v); data[i]=(uint8_t)v; }
    return n;
}
static void hex_print(const uint8_t *data, size_t n) { for(size_t i=0;i<n;i++) printf("%02x", data[i]); putchar('\n'); }

static void f3(const float *v) { printf("%.9g,%.9g,%.9g", v[0], v[1], v[2]); }
static void bytes_print(const uint8_t *d, size_t n) { for (size_t i=0;i<n;i++) printf("%02x", d[i]); }

/* Each mode runs the upstream ReadFromStream function and prints every field in declaration order. */
static int parse_log(const char *mode, const uint8_t *data, size_t n) {
    SbgStreamBuffer s; sbgStreamBufferInitForRead(&s, data, n);
    #define READ(fn, v) if (fn(&v, &s) != SBG_NO_ERROR) return 3
    if (!strcmp(mode, "status")) {
        SbgEComLogStatus l; READ(sbgEComLogStatusReadFromStream, l);
        printf("%u,%u,%u,%u,%u,%u,%u,%u,%u\n", l.timeStamp, l.generalStatus, l.comStatus2, l.comStatus, l.aidingStatus, l.reserved2, l.reserved3, l.uptime, l.cpuUsage);
    } else if (!strcmp(mode, "imufull")) {
        SbgEComLogImuLegacy l; READ(sbgEComLogImuLegacyReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.accelerometers); putchar(','); f3(l.gyroscopes);
        printf(",%.9g,", l.temperature); f3(l.deltaVelocity); putchar(','); f3(l.deltaAngle); putchar('\n');
    } else if (!strcmp(mode, "imushort")) {
        SbgEComLogImuShort l; READ(sbgEComLogImuShortReadFromStream, l);
        printf("%u,%u,%d,%d,%d,%d,%d,%d,%d\n", l.timeStamp, l.status, l.deltaVelocity[0], l.deltaVelocity[1], l.deltaVelocity[2], l.deltaAngle[0], l.deltaAngle[1], l.deltaAngle[2], l.temperature);
    } else if (!strcmp(mode, "euler")) {
        SbgEComLogEkfEuler l; READ(sbgEComLogEkfEulerReadFromStream, l);
        printf("%u,", l.timeStamp); f3(l.euler); putchar(','); f3(l.eulerStdDev);
        printf(",%u,%.9g,%.9g\n", l.status, l.magDeclination, l.magInclination);
    } else if (!strcmp(mode, "quat")) {
        SbgEComLogEkfQuat l; READ(sbgEComLogEkfQuatReadFromStream, l);
        printf("%u,%.9g,%.9g,%.9g,%.9g,", l.timeStamp, l.quaternion[0], l.quaternion[1], l.quaternion[2], l.quaternion[3]); f3(l.eulerStdDev);
        printf(",%u,%.9g,%.9g\n", l.status, l.magDeclination, l.magInclination);
    } else if (!strcmp(mode, "nav")) {
        SbgEComLogEkfNav l; READ(sbgEComLogEkfNavReadFromStream, l);
        printf("%u,", l.timeStamp); f3(l.velocity); putchar(','); f3(l.velocityStdDev);
        printf(",%.17g,%.17g,%.17g,%.9g,", l.position[0], l.position[1], l.position[2], l.undulation); f3(l.positionStdDev);
        printf(",%u\n", l.status);
    } else if (!strcmp(mode, "velbody")) {
        SbgEComLogEkfVelBody l; READ(sbgEComLogEkfVelBodyReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.velocity); putchar(','); f3(l.velocityStdDev); putchar('\n');
    } else if (!strcmp(mode, "rotaccel")) {
        SbgEComLogEkfRotAccel l; READ(sbgEComLogEkfRotAccelReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.rate); putchar(','); f3(l.acceleration); putchar('\n');
    } else if (!strcmp(mode, "velocity")) {
        SbgEComLogVelocity l; READ(sbgEComLogVelocityReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.velocity); putchar(','); f3(l.velocityStd); putchar('\n');
    } else if (!strcmp(mode, "depth")) {
        SbgEComLogDepth l; READ(sbgEComLogDepthReadFromStream, l);
        printf("%u,%u,%.9g,%.9g\n", l.timeStamp, l.status, l.pressure, l.depth);
    } else if (!strcmp(mode, "dvl")) {
        SbgEComLogDvl l; READ(sbgEComLogDvlReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.velocity); putchar(','); f3(l.velocityQuality); putchar('\n');
    } else if (!strcmp(mode, "event")) {
        SbgEComLogEvent l; READ(sbgEComLogEventReadFromStream, l);
        printf("%u,%u,%u,%u,%u,%u\n", l.timeStamp, l.status, l.timeOffset0, l.timeOffset1, l.timeOffset2, l.timeOffset3);
    } else if (!strcmp(mode, "mag")) {
        SbgEComLogMag l; READ(sbgEComLogMagReadFromStream, l);
        printf("%u,%u,", l.timeStamp, l.status); f3(l.magnetometers); putchar(','); f3(l.accelerometers); putchar('\n');
    } else if (!strcmp(mode, "odometer")) {
        SbgEComLogOdometer l; READ(sbgEComLogOdometerReadFromStream, l);
        printf("%u,%u,%.9g\n", l.timeStamp, l.status, l.velocity);
    } else if (!strcmp(mode, "diag")) {
        SbgEComLogDiagData l; memset(&l, 0, sizeof l); READ(sbgEComLogDiagReadFromStream, l);
        printf("%u,%u,%u,%s\n", l.timestamp, (unsigned)l.type, (unsigned)l.errorCode, l.string);
    } else if (!strcmp(mode, "session")) {
        SbgEComLogSessionInfo l; READ(sbgEComLogSessionInfoReadFromStream, l);
        printf("%u,%u,", l.pageIndex, l.nrPages); bytes_print((const uint8_t *)l.buffer, l.size); putchar('\n');
    } else if (!strcmp(mode, "vibfft")) {
        SbgEComLogVibMonFft l; READ(sbgEComLogVibMonFftReadFromStream, l);
        printf("%u,%u,", l.pageIndex, l.nrPages); bytes_print(l.buffer, l.size); putchar('\n');
    } else return 2;
    return 0;
}

int main(int argc, char **argv) {
    if (argc < 3) return 2;
    uint8_t data[4096]; size_t n=hex_decode(argv[2], data);
    if (!strcmp(argv[1], "crc")) { printf("%04x\n", sbgCrc16Compute(data,n)); return 0; }
    if (!strcmp(argv[1], "frame")) {
        if (argc != 5 || n > 4086) return 2;
        unsigned cls=(unsigned)strtoul(argv[3],0,0), id=(unsigned)strtoul(argv[4],0,0);
        uint8_t out[4096]={0xff,0x5a,(uint8_t)id,(uint8_t)cls,(uint8_t)n,(uint8_t)(n>>8)};
        memcpy(out+6,data,n); uint16_t crc=sbgCrc16Compute(out+2,n+4);
        out[6+n]=(uint8_t)crc; out[7+n]=(uint8_t)(crc>>8); out[8+n]=0x33;
        hex_print(out,n+9); return 0;
    }
    if (!strcmp(argv[1], "imu")) {
        SbgStreamBuffer stream; SbgEComLogImuLegacy log;
        sbgStreamBufferInitForRead(&stream,data,n);
        if (sbgEComLogImuLegacyReadFromStream(&log,&stream) != SBG_NO_ERROR) return 3;
        printf("%u,%u,%.9g,%.9g,%.9g\n",log.timeStamp,log.status,log.accelerometers[0],log.temperature,log.deltaAngle[2]);
        return 0;
    }
    return parse_log(argv[1], data, n);
}
