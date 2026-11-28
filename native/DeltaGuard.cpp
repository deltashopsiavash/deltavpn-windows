// Dedicated persistent WFP ALE filters. Never change global firewall defaults.
#define WIN32_LEAN_AND_MEAN
#include <winsock2.h>
#include <windows.h>
#include <initguid.h>
#include <fwpmu.h>
#include <iphlpapi.h>
#include <cstdio>
#include <cwchar>
#pragma comment(lib,"fwpuclnt.lib")
#pragma comment(lib,"iphlpapi.lib")
#pragma comment(linker,"/manifestuac:\"level='requireAdministrator' uiAccess='false'\"")
static const GUID sub={0xc917f6b0,0x1ed4,0x4f8d,{0xb0,0x8e,0x39,0x57,0xdd,0x82,0x6a,0x31}};
static GUID Key(int i){GUID g=sub;g.Data1+=1+i;return g;}
static constexpr int count=12;
static DWORD Remove(HANDLE h){
    for(int i=0;i<count;i++){GUID k=Key(i);DWORD r=FwpmFilterDeleteByKey0(h,&k);if(r&&r!=FWP_E_FILTER_NOT_FOUND)return r;}
    DWORD r=FwpmSubLayerDeleteByKey0(h,&sub);return r==FWP_E_SUBLAYER_NOT_FOUND?0:r;
}
static DWORD Add(HANDLE h,int idx,const GUID& layer,FWP_ACTION_TYPE action,UINT8 weight,FWPM_FILTER_CONDITION0* c){
    FWPM_FILTER0 f={};f.filterKey=Key(idx);
    f.displayData.name=const_cast<wchar_t*>(L"Delta VPN Kill Switch");f.flags=FWPM_FILTER_FLAG_PERSISTENT;
    f.layerKey=layer;f.subLayerKey=sub;f.weight.type=FWP_UINT8;f.weight.uint8=weight;
    f.action.type=action;f.numFilterConditions=c?1:0;f.filterCondition=c;
    return FwpmFilterAdd0(h,&f,nullptr,nullptr);
}
static DWORD Install(HANDLE h,wchar_t** paths,bool validate){
    NET_LUID luid={};
    DWORD r=validate?ConvertInterfaceIndexToLuid(1,&luid):ConvertInterfaceAliasToLuid(L"DeltaVPN",&luid);
    if(r)return r;
    FWP_BYTE_BLOB* app[3]={};
    for(int i=0;i<3;i++){
        r=FwpmGetAppIdFromFileName0(paths[i],&app[i]);
        if(r){for(auto& v:app)if(v)FwpmFreeMemory0(reinterpret_cast<void**>(&v));return r;}
    }
    r=FwpmTransactionBegin0(h,0);
    if(!r){
        r=Remove(h);
        FWPM_SUBLAYER0 sl={};sl.subLayerKey=sub;sl.displayData.name=const_cast<wchar_t*>(L"Delta VPN Kill Switch");
        sl.flags=FWPM_SUBLAYER_FLAG_PERSISTENT;sl.weight=0xff00;
        if(!r)r=FwpmSubLayerAdd0(h,&sl,nullptr);
        for(int family=0;family<2&&!r;family++){
            const GUID& layer=family?FWPM_LAYER_ALE_AUTH_CONNECT_V6:FWPM_LAYER_ALE_AUTH_CONNECT_V4;
            int n=family*6;
            FWPM_FILTER_CONDITION0 c={};
            c.fieldKey=FWPM_CONDITION_ALE_APP_ID;c.matchType=FWP_MATCH_EQUAL;c.conditionValue.type=FWP_BYTE_BLOB_TYPE;
            for(int i=0;i<3&&!r;i++){c.conditionValue.byteBlob=app[i];r=Add(h,n+i,layer,FWP_ACTION_PERMIT,15,&c);}
            c={};c.fieldKey=FWPM_CONDITION_FLAGS;c.matchType=FWP_MATCH_FLAGS_ALL_SET;c.conditionValue.type=FWP_UINT32;c.conditionValue.uint32=FWP_CONDITION_FLAG_IS_LOOPBACK;
            if(!r)r=Add(h,n+3,layer,FWP_ACTION_PERMIT,14,&c);
            c={};c.fieldKey=FWPM_CONDITION_IP_LOCAL_INTERFACE;c.matchType=FWP_MATCH_EQUAL;c.conditionValue.type=FWP_UINT64;c.conditionValue.uint64=&luid.Value;
            if(!r)r=Add(h,n+4,layer,FWP_ACTION_PERMIT,14,&c);
            if(!r)r=Add(h,n+5,layer,FWP_ACTION_BLOCK,0,nullptr);
        }
        if(r||validate)FwpmTransactionAbort0(h);else {r=FwpmTransactionCommit0(h);if(r)FwpmTransactionAbort0(h);}
    }
    for(auto& v:app)if(v)FwpmFreeMemory0(reinterpret_cast<void**>(&v));
    return r;
}
int wmain(int argc,wchar_t** argv){
    if(argc<2)return 2;
    HANDLE h=nullptr;DWORD r=FwpmEngineOpen0(nullptr,RPC_C_AUTHN_WINNT,nullptr,nullptr,&h);
    if(r)return 2;
    int result=2;
    if(wcscmp(argv[1],L"status")==0){
        int found=0;bool error=false;
        for(int i=0;i<count;i++){GUID k=Key(i);FWPM_FILTER0* f=nullptr;DWORD x=FwpmFilterGetByKey0(h,&k,&f);if(!x){found++;FwpmFreeMemory0(reinterpret_cast<void**>(&f));}else if(x!=FWP_E_FILTER_NOT_FOUND)error=true;}
        result=error?2:found==count?0:found==0?1:2;
    }else if(wcscmp(argv[1],L"off")==0){
        r=FwpmTransactionBegin0(h,0);
        if(!r){r=Remove(h);if(r)FwpmTransactionAbort0(h);else r=FwpmTransactionCommit0(h);}
        result=r?2:0;
    }else if(argc==5&&(wcscmp(argv[1],L"on")==0||wcscmp(argv[1],L"validate")==0)){
        r=Install(h,argv+2,wcscmp(argv[1],L"validate")==0);result=r?2:0;
    }
    if(r)fwprintf(stderr,L"DeltaGuard error 0x%08lx\n",r);
    FwpmEngineClose0(h);return result;
}