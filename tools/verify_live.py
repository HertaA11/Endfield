"""Independent loopback integration probe using the dumped client descriptor.

This simulates a client. It is NOT proof that the real game's UI entered a scene.
Creates/uses only local test accounts in the configured loopback database.
The optional reward regression creates a fresh account or requires a reserved
mock test UID; it does not modify the real client's account.
"""
import argparse
from collections import Counter
from datetime import datetime, timezone
import json
from pathlib import Path
import re
import socket
import struct
import sys
import time
import urllib.request
import uuid
import zlib
sys.path.insert(0,str(Path(__file__).parent/'python'))
from google.protobuf import descriptor_pb2, descriptor_pool, message_factory
from cryptography.hazmat.primitives import serialization
from cryptography.hazmat.primitives.asymmetric import rsa,padding
from cryptography.hazmat.primitives.ciphers import Cipher,algorithms
from verify_dispatch import loopback_http, parse_local_game_endpoint

def probe(root, report, mock_uid=None, reflow_reward=False, account_name='codex172', expected_reflow=None, story=False, create_role=False, expected_profile=None):
    config = json.loads((root / 'run/server_config.json').read_text(encoding='utf-8-sig'))
    use_encryption = config.get('serverOptions', {}).get('useEncryption', True)
    report['transport'] = 'rsa-chacha20' if use_encryption else 'plaintext'
    report['account_mode'] = 'sdk-grant' if mock_uid is None else 'local-mock'
    report['story_mode'] = story
    if mock_uid is not None:
        report['local_mock_uid'] = mock_uid
    base, http = loopback_http(config['dispatchServer'])
    def require(ok,name):
        report['checks'][name]=bool(ok)
        if not ok:raise ValueError(name)
    def get(path):
        with http.open(base + path, timeout=10) as response:
            return json.load(response)
    def post(path,data):
        request=urllib.request.Request(base+path,json.dumps(data).encode(),{'Content-Type':'application/json'})
        with http.open(request,timeout=10) as response:return json.load(response)
    status=get('/serverStatus')
    if story:
        require(mock_uid is not None and mock_uid.startswith('9172172')
                and mock_uid in config.get('serverOptions', {}).get('storyModeUids', []),
                'story regression uses a separate configured test UID')
    require(status['gameVersion']=='1.7.2','HTTP server advertises current version')
    if reflow_reward and mock_uid is not None:
        require(re.fullmatch(r'9172172\d{10}', mock_uid) is not None,
                'reflow mock regression uses a reserved test UID')
    if mock_uid is None:
        account=post('/user/auth/v1/register',{'email':account_name+'@local.invalid','password':'local-test-only','code':'','appCode':''})
        if account.get('status')!=0:
            account=post('/user/auth/v1/token_by_phone_password',{'phone':account_name,'password':'local-test-only'})
        require(account.get('status')==0,'local test account authenticated')
        grant=post('/user/oauth2/v2/grant',{'token':account['data']['token'],'appCode':'','type':1})
        require(grant.get('status')==0,'HTTP grant issued')
        channel=post('/u8/user/auth/v2/token_by_channel_token',{'channelToken':json.dumps({'code':grant['data']['code']})})
        require(channel.get('status')==0,'U8 channel token exchanged')
        game_grant=post('/u8/user/auth/v2/grant',{'token':channel['data']['token'],'appCode':'','type':1})
        require(game_grant.get('status')==0 and game_grant['data']['uid']==grant['data']['uid'],'U8 game grant issued for the same account')
        require(bool(game_grant['data']['code']) and game_grant['data']['code']!=account['data']['token'],'U8 game code is distinct from account token')
        login_uid = game_grant['data']['uid']
        login_token = game_grant['data']['code']
    else:
        login_uid = mock_uid
        login_token = 'test'
    report['login_uid'] = login_uid
    if expected_reflow is not None:
        require(login_uid == expected_reflow['login_uid'],
                'relogin authenticates the same reflow test account')
    game_endpoint = parse_local_game_endpoint(get('/get_server_list'))
    game_settings = config['gameServer']
    require(game_endpoint == (game_settings['accessAddress'], game_settings['accessPort']),
            'Client game server list advertises the configured loopback game endpoint')
    report['game_endpoint'] = {'host': game_endpoint[0], 'port': game_endpoint[1]}
    server_list=post('/game/server/v1/server_list',{})
    require(server_list.get('status')==0,'SDK game server list returned')
    endpoints=[endpoint for server in server_list['data']['serverList'] for endpoint in json.loads(server['serverDomain'])]
    require(any((endpoint['host'], endpoint['port']) == game_endpoint for endpoint in endpoints),
            'SDK server list advertises local game endpoint')
    descriptors=descriptor_pb2.FileDescriptorSet.FromString((root/'exports/protocol/Endfield.current.pb').read_bytes())
    pool=descriptor_pool.DescriptorPool()
    for file in descriptors.file:pool.Add(file)
    def msg(name,**kwargs):return message_factory.GetMessageClass(pool.FindMessageTypeByName(name))(**kwargs)
    names={re.sub('_','',m.name).lower():m.name for f in descriptors.file for m in f.message_type}
    ids=json.loads((root/'exports/protocol/command-ids.json').read_text())
    cs,sc=ids['CSMessageID'],ids['SCMessageID']; sc_names={v:k for k,v in sc.items()}
    private = None
    public = b''
    if use_encryption:
        private = rsa.generate_private_key(public_exponent=65537, key_size=1024)
        public = private.public_key().public_bytes(serialization.Encoding.PEM, serialization.PublicFormat.SubjectPublicKeyInfo)
    # LoginGSNode reads U8AuthV2Result.oauth2Code (+0x18), not oauth2Token.
    login=msg('MSG_A1',a1=login_uid,a2=login_token,a6='1.7.2',a8=public,a9=1)
    tx = rx = None
    sequence = 0
    last_head = None
    received = Counter()
    fragments = {}
    state = {}
    sock = socket.create_connection(game_endpoint, timeout=20)
    sock.settimeout(20)

    def build_frame(command, body):
        nonlocal sequence
        sequence += 1
        raw = body.SerializeToString()
        head = msg(
            'CSHead', msgid=cs[command], up_seqid=sequence,
            total_pack_count=1, checksum=zlib.crc32(raw),
        ).SerializeToString()
        frame = struct.pack('<BH', len(head), len(raw)) + head + raw
        return sequence, frame

    def send(command, body, split=False):
        request_sequence, frame = build_frame(command, body)
        if tx:
            frame = frame[:3] + tx.update(frame[3:])
        if split:
            for chunk in (frame[:1], frame[1:3], frame[3:7], frame[7:]):
                sock.sendall(chunk)
        else:
            sock.sendall(frame)
        return request_sequence
    def exact(length):
        data=bytearray()
        while len(data)<length:
            part=sock.recv(length-len(data))
            if not part:raise ConnectionError('Server closed connection')
            data.extend(part)
        return bytes(data)
    def receive():
        nonlocal last_head
        prefix=exact(3);hlen,blen=struct.unpack('<BH',prefix)
        payload=exact(hlen+blen)
        if rx:payload=rx.update(payload)
        head=msg('CSHead');head.ParseFromString(payload[:hlen]);body=payload[hlen:]
        require(zlib.crc32(body)==head.checksum,'received frame CRC32 valid')
        require(not head.is_compress,'initial sync uses supported uncompressed frames')
        if head.total_pack_count>1:
            key=(head.msgid,head.down_seqid)
            parts=fragments.setdefault(key,{})
            parts[head.current_pack_index]=body
            if len(parts)<head.total_pack_count:return None,None
            body=b''.join(parts[i] for i in range(head.total_pack_count));del fragments[key]
        name=sc_names.get(head.msgid,str(head.msgid));received[name]+=1
        typename='MSG_B1' if name=='ScLogin' else names.get(name.lower())
        if not typename:raise ValueError('No current descriptor for '+name)
        value=msg(typename);value.ParseFromString(body)
        if name=='ScNtfErrorCode':raise ValueError(str(value))
        # These messages contain absolute stack counts, including reward
        # updates. Observe the real protocol rather than reading the database.
        inventory = state.setdefault('inventory', {})
        if name == 'ScSyncWallet':
            inventory.update((money.id, money.amount) for money in value.money_list)
        if name in ('ScItemBagScopeSync', 'ScItemBagScopeModify'):
            field = 'stackable_items' if name == 'ScItemBagScopeSync' else 'items'
            for depots in (value.depot, value.factory_depot):
                for depot in depots.values():
                    inventory.update(getattr(depot, field))
        last_head = head
        return name,value
    try:
        send('CsLogin',login,split=True)
        name,response=receive();require(name=='ScLogin','plaintext login response received')
        if use_encryption:
            key=private.decrypt(response.f3,padding.PKCS1v15());nonce=response.f4
            require(len(key)==32 and len(nonce)==12,'RSA PKCS1 key and 12-byte nonce handshake')
            tx=Cipher(algorithms.ChaCha20(key,struct.pack('<I',1)+nonce),mode=None).encryptor()
            rx=Cipher(algorithms.ChaCha20(key,struct.pack('<I',1)+nonce),mode=None).decryptor()
        else:
            require(not response.f3 and not response.f4, 'plaintext login omits RSA key and nonce')
        ping_check = 'encrypted split TCP ping roundtrip' if use_encryption else 'plaintext split TCP ping roundtrip'
        send('CsPing',msg('CS_PING',client_ts=172172172),split=True)
        scene_sent=False;stability_ping=False;deadline=time.monotonic()+40
        while time.monotonic()<deadline:
            name,value=receive()
            if name == 'ScFactorySync':
                require(value.HasField('decorate'), 'factory sync includes decorate data')
            if name == 'ScSpaceshipSync':
                require(value.HasField('assist_data'), 'spaceship sync includes assist data')
            if name == 'ScSyncAllBitset':
                state['bitset_types'] = {entry.type for entry in value.bitset}
            if name == 'ScSyncBaseData':
                state['profile'] = {'role_name': value.role_name, 'gender': value.gender}
                if expected_profile is not None:
                    require(state['profile'] == expected_profile, 'created story profile survives relogin')
            if name == 'ScCreateRole':
                require(last_head.up_seqid == state['create_role_sequence'], 'role creation acknowledges its request')
                require(state.get('profile') == {'role_name': 'Story verification', 'gender': 2},
                        'role creation refreshes selected name and gender before its completion response')
                report['created_profile'] = dict(state['profile'])
                send('CsSceneLoadFinish', msg('CS_SCENE_LOAD_FINISH', scene_num_id=state['scene_num_id']))
                scene_sent = True
            if name == 'ScSyncAllRoleScene':
                state['unlocked_areas'] = {(scene.scene_id, area)
                                           for scene in value.unlock_area_info for area in scene.unlock_area_id}
            if name == 'ScSyncAllMission':
                state['missions'] = value
            if name == 'ScActivitySync':
                disabled_activities = set(config.get('serverOptions', {}).get('disabledActivityIds') or [])
                require(disabled_activities.isdisjoint(activity.id for activity in value.info),
                        'activities disabled for unavailable client UI are excluded from sync')
                activity_fields = {
                    1: 'base_multi_stage',
                    6: 'base_multi_stage',
                    9: 'char_trial',
                    14: 'lottery',
                    28: 'calendar_checkin',
                    42: 'reflow_new',
                    45: 'invite_back',
                }
                for activity in value.info:
                    field = activity_fields.get(activity.typ)
                    if field is None:
                        continue
                    require(activity.HasField('data') and activity.data.WhichOneof('data') == field,
                            f'activity type {activity.typ} includes {field} data')
                    if activity.typ == 6:
                        state['starter_activity_initialized'] = True
                    if field == 'lottery':
                        require(activity.data.lottery.HasField('lottery'),
                                'lottery activity includes its lottery instance')
                    if field == 'reflow_new':
                        require(activity.data.reflow_new.HasField('checkin'),
                                'reflow activity includes checkin data')
                        state.setdefault('reflow', {})[activity.id] = activity.data.reflow_new.one_time_reward_received
            if name=='ScPing':
                if value.client_ts==172172172:require(True,ping_check)
                elif value.client_ts==172172173:require(True,'connection remains alive after entity synchronization')
                else:raise ValueError('Unexpected ping response timestamp')
            if name=='ScChangeSceneBeginNotify':
                state['loading_scene_num_id']=value.scene_num_id
            if name=='ScEnterSceneNotify':
                require(value.scene_num_id == state.get('loading_scene_num_id'),
                        'scene change and enter notifications agree on scene number')
                state['scene_num_id']=value.scene_num_id
                state['scene_id']=value.scene_id
                if create_role:
                    state['create_role_sequence'] = send('CsCreateRole', msg('CS_CREATE_ROLE',
                                                         role_name='Story verification', gender=2))
                else:
                    send('CsSceneLoadFinish',msg('CS_SCENE_LOAD_FINISH',scene_num_id=value.scene_num_id),split=True)
                    scene_sent=True
            if name=='ScSelfSceneInfo':
                require(scene_sent and value.scene_num_id == state['scene_num_id'], 'simulated scene load acknowledged')
                require(value.scene_id == state['scene_id'] and value.scene_id != 0,
                        'enter notification and scene sync agree on scene instance')
                if story:
                    require(not any(script.state in (3, 4) for script in value.level_scripts),
                            'opening scene does not replay active or running states on entry')
                    trigger_count = 0
                    for script in value.level_scripts:
                        source = root / 'exports/server-resources/Json/LevelScriptData/indie_dg002' / f'{script.script_id}.json'
                        configured = json.loads(source.read_text(encoding='utf-8-sig')).get('triggerVolumes') or {}
                        expected_slots = {int(slot) for slot in configured}
                        actual_slots = {volume.script_local_id for volume in script.trigger_volume_infos}
                        require(actual_slots == expected_slots,
                                f'opening script {script.script_id} includes its configured trigger volumes')
                        require(all(not volume.is_hidden and volume.trigger_count == 0
                                    for volume in script.trigger_volume_infos),
                                f'opening script {script.script_id} initializes available trigger volumes')
                        trigger_count += len(actual_slots)
                    report['initialized_trigger_volume_count'] = trigger_count
                    require(trigger_count == 97,
                            'opening scene initializes all 97 configured trigger volumes')
                    send('CsSceneSetLevelScriptActive', msg('CS_SCENE_SET_LEVEL_SCRIPT_ACTIVE',
                         scene_num_id=87, script_id=8700000016, is_active=True))
                    state['opening_wall_start_sequence'] = send('CsSceneSetLevelScriptStart',
                        msg('CS_SCENE_SET_LEVEL_SCRIPT_START', scene_num_id=87, script_id=8700000016, is_start=True))
            if (name == 'ScSceneLevelScriptStateNotify' and value.script_id == 8700000016
                    and value.state == 4 and story):
                require(last_head.up_seqid == state['opening_wall_start_sequence'],
                        'opening wall script acknowledges its start')
                state['opening_wall_script_running'] = True
            if name == 'ScSceneTriggerClientLevelScriptEvent' and value.event_name == '#106ce5e7':
                require(story and value.scene_num_id == 87 and value.script_id == 8700000016
                        and state.get('opening_wall_script_running', False),
                        'opening wall event follows the client script start acknowledgement')
                state['opening_wall_event_received'] = True
            if received['ScObjectEnterView'] and received['ScSyncGameMode'] and not stability_ping:
                # The old async-void entity update could fail after ScSelfSceneInfo was sent.
                time.sleep(1)
                send('CsPing',msg('CS_PING',client_ts=172172173),split=True);stability_ping=True
            if (scene_sent and report['checks'].get('connection remains alive after entity synchronization')
                    and received['ScSyncFullDataEnd'] and (not story or state.get('opening_wall_event_received'))):
                break
        require(received['ScSyncFullDataEnd']>0,'initial full sync completed')
        require(received['ScSelfSceneInfo']>0,'scene response parsed with current descriptor')
        require(received['ScObjectEnterView']>0,'scene objects parsed with current descriptor')
        require(report['checks'].get('connection remains alive after entity synchronization'),'post-spawn connection stability')
        require(all(received[name] > 0 for name in ('ScFactorySync', 'ScSpaceshipSync', 'ScActivitySync')),
                'initial factory spaceship and activity sync received')
        require(state.get('starter_activity_initialized', False),
                'starter gacha activity includes multi-stage reward state')
        require(bool(state.get('unlocked_areas')), 'role scene sync includes unlocked map regions')
        report['unlocked_area_count'] = len(state['unlocked_areas'])
        if story:
            require(state.get('opening_wall_event_received', False),
                    'story account receives the opening wall event on scene entry')
            missions = state.get('missions')
            require(missions is not None and missions.track_mission_id == 'e0m0',
                    'story account tracks the opening main mission')
            require('e0m0_q#1' in missions.cur_quests and missions.cur_quests['e0m0_q#1'].quest_state == 2,
                    'story account starts with opening quest 1 in progress')
            require(all(scene == 'indie_dg002' for scene, area in state['unlocked_areas']),
                    'story account keeps other world regions locked')
            report['tracked_mission'] = missions.track_mission_id
            event_sequence = send('CsMissionEventTrigger', msg('CS_MISSION_EVENT_TRIGGER',
                                  missionId='e0m0', event_name='__local_story_probe__'))
            while True:
                name, value = receive()
                if name == 'ScMissionEventTrigger':
                    require(value.missionId == 'e0m0' and value.event_name == '__local_story_probe__'
                            and last_head.up_seqid == event_sequence,
                            'story mission event acknowledges delivery without inventing completion')
                    break
            for command, message_type, expected in (
                ('CsStopTrackingMission', 'CS_STOP_TRACKING_MISSION', ''),
                ('CsTrackMission', 'CS_TRACK_MISSION', 'e0m0'),
            ):
                body = msg(message_type, **({'mission_id': expected} if expected else {}))
                track_sequence = send(command, body)
                while True:
                    name, value = receive()
                    if name == 'ScTrackMissionChange':
                        require(value.mission_id == expected and last_head.up_seqid == track_sequence,
                                f'{command} updates story tracking and acknowledges its request')
                        break
        else:
            area_table = json.loads((root / 'exports/server-resources/TableCfg/SceneAreaTable.json').read_text(encoding='utf-8-sig'))
            installed_scenes = {json.loads(path.read_text(encoding='utf-8-sig'))['m_id']
                                for path in (root / 'exports/server-resources/Json/LevelConfig').rglob('*.json')}
            require(all((area['sceneId'], area['areaId']) in state['unlocked_areas']
                        for area in area_table.values() if area['sceneId'] in installed_scenes),
                    'free test account unlocks all installed map regions')
        report['scene_num_id']=state['scene_num_id']
        report['scene_id']=state['scene_id']
        if reflow_reward or expected_reflow is not None:
            report['initial_reflow_claimed'] = dict(state.get('reflow', {}))
        if expected_reflow is not None:
            report['relogin_reward_inventory'] = {
                item_id: state['inventory'].get(item_id, 0) for item_id in expected_reflow['inventory']
            }
            require(all(state.get('reflow', {}).get(activity_id) is True
                        for activity_id in expected_reflow['activities']),
                    'relogin activity sync preserves claimed reflow rewards')
            require(all(state['inventory'].get(item_id, 0) == amount
                        for item_id, amount in expected_reflow['inventory'].items()),
                    'relogin inventory preserves reflow rewards without duplication')

        # Inner frames remain plaintext inside CS_MERGE_MSG. Only the enclosing
        # frame uses the session cipher, matching normal merged client traffic.
        freeze_requests = (
            ('CsGameTimeFreezeStartReq', 'CS_GAME_TIME_FREEZE_START_REQ', 'ScGameTimeFreezeStartRsp', 7, True),
            ('CsGameTimeFreezeStartReq', 'CS_GAME_TIME_FREEZE_START_REQ', 'ScGameTimeFreezeStartRsp', 8, True),
            ('CsGameTimeFreezeEndReq', 'CS_GAME_TIME_FREEZE_END_REQ', 'ScGameTimeFreezeEndRsp', 7, True),
            ('CsGameTimeFreezeEndReq', 'CS_GAME_TIME_FREEZE_END_REQ', 'ScGameTimeFreezeEndRsp', 8, False),
        )
        inner_frames = []
        expected_freeze_responses = []
        for command, message_type, response_name, reason, expected_state in freeze_requests:
            inner_sequence, inner_frame = build_frame(command, msg(message_type, reason=reason))
            inner_frames.append(inner_frame)
            expected_freeze_responses.append((response_name, reason, expected_state, inner_sequence))
        friend_sequence, friend_frame = build_frame('CsFriendListSimpleSync', msg('CS_FRIEND_LIST_SIMPLE_SYNC'))
        inner_frames.append(friend_frame)
        outer_sequence = send('CsMergeMsg', msg('CS_MERGE_MSG', msg=b''.join(inner_frames)), split=True)
        inner_sequences = [expected[3] for expected in expected_freeze_responses] + [friend_sequence]
        require(len(set(inner_sequences)) == len(inner_sequences) and max(inner_sequences) < outer_sequence,
                'merged freeze requests use distinct inner sequences before outer sequence')
        freeze_response_count = 0
        deadline = time.monotonic() + 20
        while freeze_response_count < len(expected_freeze_responses) and time.monotonic() < deadline:
            name, value = receive()
            if name not in ('ScGameTimeFreezeStartRsp', 'ScGameTimeFreezeEndRsp'):
                continue
            expected_name, reason, expected_state, inner_sequence = expected_freeze_responses[freeze_response_count]
            require(name == expected_name and value.reason == reason and value.in_time_freeze == expected_state,
                    f'merged freeze response {freeze_response_count + 1} preserves reason and aggregate state')
            require(last_head.up_seqid == inner_sequence,
                    f'merged freeze response {freeze_response_count + 1} acknowledges inner request sequence')
            freeze_response_count += 1
        require(freeze_response_count == len(expected_freeze_responses), 'all merged freeze requests acknowledged')

        # This existing handler sends without an explicit sequence argument.
        # It exercises the request scope around NotifyManager, including merges.
        friend_response_received = False
        deadline = time.monotonic() + 20
        while not friend_response_received and time.monotonic() < deadline:
            name, value = receive()
            if name != 'ScFriendListSimpleSync':
                continue
            require(last_head.up_seqid == friend_sequence,
                    'implicit response acknowledges its inner merged request sequence')
            friend_response_received = True
        require(friend_response_received, 'merged request with implicit response acknowledged')

        # Clear a type absent from the initial sync so the regression does not
        # remove any of the test account's existing unlock or collection bits.
        bitset_type = 100001
        require('bitset_types' in state and bitset_type not in state['bitset_types'],
                'bitset clear regression uses an unused type')
        bitset_sequence = send('CsBitsetRemoveAll', msg('CS_BITSET_REMOVE_ALL', type=bitset_type), split=True)
        bitset_response_received = False
        deadline = time.monotonic() + 20
        while not bitset_response_received and time.monotonic() < deadline:
            name, value = receive()
            if name != 'ScBitsetRemoveAll':
                continue
            require(value.type == bitset_type, 'bitset remove all response preserves requested type')
            require(last_head.up_seqid == bitset_sequence, 'bitset remove all acknowledges request sequence')
            bitset_response_received = True
        require(bitset_response_received, 'unused bitset type clear acknowledged')

        if reflow_reward:
            reflow_activities = state.get('reflow', {})
            require(bool(reflow_activities), 'reflow reward regression has initialized activities')
            require(not any(reflow_activities.values()),
                    'reflow reward regression starts with a fresh test account')
            reflow_table = json.loads((root / 'exports/server-resources/TableCfg/ActivityReflowTable.json').read_text(encoding='utf-8-sig'))
            reward_table = json.loads((root / 'exports/server-resources/TableCfg/RewardTable.json').read_text(encoding='utf-8-sig'))
            tested_items = set()
            for activity_id in sorted(reflow_activities):
                reward_id = reflow_table[activity_id]['reflowCfg']['oneTimeRewardId']
                bundles = reward_table[reward_id]['itemBundles']
                expected_items = Counter()
                for bundle in bundles:
                    expected_items[bundle['id']] += bundle['count']
                require(bool(expected_items) and all(amount > 0 for amount in expected_items.values()),
                        f'{activity_id} has deterministic configured rewards')
                tested_items.update(expected_items)
                before = {item_id: state['inventory'].get(item_id, 0) for item_id in expected_items}
                for attempt in ('first', 'repeat'):
                    counts_before = received.copy()
                    request_sequence = send('CsActivityReflowNewGainOneTimeReward',
                                            msg('CS_ACTIVITY_REFLOW_NEW_GAIN_ONE_TIME_REWARD', activity_id=activity_id),
                                            split=True)
                    response_received = False
                    deadline = time.monotonic() + 20
                    while not response_received and time.monotonic() < deadline:
                        name, value = receive()
                        if name != 'ScActivityReflowNewGainOneTimeReward':
                            continue
                        require(value.activity_id == activity_id and value.one_time_reward_received,
                                f'{activity_id} {attempt} reward response confirms the requested activity')
                        require(last_head.up_seqid == request_sequence,
                                f'{activity_id} {attempt} reward response acknowledges request sequence')
                        response_received = True
                    require(response_received, f'{activity_id} {attempt} reward request completes')
                    # A ping acts as a protocol barrier so delayed reward pushes
                    # cannot accidentally make the duplicate check pass.
                    barrier_ts = 172172180 + len(tested_items) * 2 + (attempt == 'repeat')
                    barrier_sequence = send('CsPing', msg('CS_PING', client_ts=barrier_ts))
                    barrier_received = False
                    deadline = time.monotonic() + 20
                    while not barrier_received and time.monotonic() < deadline:
                        name, value = receive()
                        if name == 'ScPing' and value.client_ts == barrier_ts:
                            require(last_head.up_seqid == barrier_sequence,
                                    f'{activity_id} {attempt} reward barrier acknowledges request sequence')
                            barrier_received = True
                    require(barrier_received, f'{activity_id} {attempt} reward connection remains responsive')
                    require(all(state['inventory'].get(item_id, 0) == before[item_id] + amount
                                for item_id, amount in expected_items.items()),
                            f'{activity_id} {attempt} reward inventory equals exactly one configured grant')
                    if attempt == 'repeat':
                        require(all(received[name] == counts_before[name] for name in
                                    ('ScItemBagScopeModify', 'ScSyncWallet', 'ScWalletSyncMoney')),
                                f'{activity_id} repeated reward sends no extra inventory mutation')
            report['reflow_claims'] = {
                'login_uid': login_uid,
                'activities': sorted(reflow_activities),
                'inventory': {item_id: state['inventory'].get(item_id, 0) for item_id in sorted(tested_items)},
            }
            # Save is intentionally queued by this server. Its disconnect path
            # drains that queue before disconnecting the socket. Wait for that
            # observable completion instead of racing a new login against the
            # old connection's pending writes (or adding an arbitrary sleep).
            sock.shutdown(socket.SHUT_WR)
            sock.settimeout(40)
            while sock.recv(65536):
                pass
            require(True, 'reward test disconnect completes before relogin')
        if story:
            sock.shutdown(socket.SHUT_WR)
            sock.settimeout(40)
            while sock.recv(65536):
                pass
            require(True, 'story test disconnect completes before relogin')
    finally:
        sock.close();report['messages']=dict(received)


def run(root, output_path=None, mock_uid=None, reflow_reward=False, story=False, create_role=False):
    report = {
        'probe': 'independent simulated client',
        'real_game_client': False,
        'timestamp_utc': datetime.now(timezone.utc).isoformat(),
        'checks': {},
        'messages': {},
    }
    try:
        # Reward checks change only newly created local accounts. A unique SDK
        # account also prevents prior probe rewards from hiding a first-grant bug.
        account_name = 'codex172reflow_' + uuid.uuid4().hex if reflow_reward else 'codex172'
        if create_role and not story:
            raise ValueError('--create-role requires an isolated --story test')
        probe(root, report, mock_uid, reflow_reward, account_name, story=story, create_role=create_role)
        if reflow_reward:
            relogin = {'checks': {}, 'messages': {}}
            report['relogin'] = relogin
            probe(root, relogin, mock_uid, account_name=account_name, expected_reflow=report['reflow_claims'])
        elif story:
            relogin = {'checks': {}, 'messages': {}}
            report['relogin'] = relogin
            probe(root, relogin, mock_uid, account_name=account_name, story=True,
                  expected_profile=report.get('created_profile'))
        report['status'] = 'pass'
    except Exception as error:
        report['status'] = 'failed'
        report['error'] = str(error)

    output = json.dumps(report, ensure_ascii=False, indent=2)
    destination = output_path if output_path is not None else root / 'triage/live-integration.json'
    destination.parent.mkdir(parents=True, exist_ok=True)
    destination.write_text(output, encoding='utf8')
    print(output)
    return report['status'] == 'pass'

if __name__=='__main__':
    ap=argparse.ArgumentParser();ap.add_argument('root',type=Path)
    ap.add_argument('--output', type=Path, help="Write this run's report to a separate path")
    ap.add_argument('--mock-uid', help="Use the server's dedicated local mock account instead of SDK grants")
    ap.add_argument('--reflow-reward', action='store_true',
                    help="Test real reflow grants and relogin on a fresh account; mock UID must be 9172172 plus 10 digits")
    ap.add_argument('--story', action='store_true', help='Verify opening story and tracking on a configured reserved test UID')
    ap.add_argument('--create-role', action='store_true', help='Exercise real role creation on the isolated story test UID')
    args=ap.parse_args();raise SystemExit(not run(args.root.resolve(), args.output, args.mock_uid, args.reflow_reward, args.story, args.create_role))
