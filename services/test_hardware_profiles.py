import importlib.util
import json
from pathlib import Path
import shutil
import sys
import tempfile
from types import SimpleNamespace
import unittest
from unittest.mock import patch

ROOT=Path(__file__).resolve().parents[1]


def load_module(name,path):
    spec=importlib.util.spec_from_file_location(name,path)
    module=importlib.util.module_from_spec(spec);spec.loader.exec_module(module)
    return module


profiles=load_module('hardware_profiles',ROOT/'tools/hardware-profile.py')
setup=load_module('profile_portable_setup',ROOT/'tools/setup-portable.py')


class HardwareProfileTests(unittest.TestCase):
    def fixture(self):
        folder=tempfile.TemporaryDirectory()
        self.addCleanup(folder.cleanup)
        root=Path(folder.name);(root/'services').mkdir()
        for name in ('config.rtx4090.json','config.rtx4090-fast.json','dialogue-models.json'):
            shutil.copy2(ROOT/'services'/name,root/'services'/name)
        return root

    def test_default_profile_enables_only_the_approved_speed_choices(self):
        # llm_stable_prefix stays off: moving patient state into the student turn caused overreactions.
        for name in ('rtx4090',):
            config=profiles.profile_config(name)
            for key in ('llm_cache_slots','llm_compact_delivery','tts_warmup',
                        'stt_warmup','speech_cache_enabled','recorded_speech_enabled'):
                self.assertIs(config[key],True,(name,key))
            for key in ('llm_stable_prefix','higgs_fast_decode','llm_short_replies','higgs_sentence_streaming','llm_mtp','higgs_allow_quantized_cast'):
                self.assertIs(config[key],False,(name,key))
            self.assertIsNone(config['llm_ordinary_word_limit'])
            self.assertEqual(config['stt_beam_size'],5)
            self.assertEqual(config['lip_sync_provider'],'rhubarb')
            self.assertEqual(config['higgs_quantization'],'bf16')
        remote=profiles.profile_config('rtx4090')
        for name in profiles.PROFILES:
            config=profiles.profile_config(name)
            self.assertEqual((config['tts_provider'],config['conversation_language'],config['stt_language']),('higgs','cnr','bs'),name)
        self.assertEqual((remote['tts_provider'],remote['conversation_language'],remote['llm_gpu_layers']),('higgs','cnr',32))

    def test_switch_roundtrip_backs_up_exact_previous_settings(self):
        root=self.fixture();path=root/'services/config.local.json'
        original=b'\xef\xbb\xbf{"custom_setting":true}'
        path.write_bytes(original)
        templates={name:(root/f'services/config.{name}.json').read_bytes() for name in profiles.PROFILES}
        # Windows clock resolution must not let rapid switches overwrite backups.
        with patch.object(profiles.time,'time_ns',return_value=123):
            profiles.select_profile('rtx4090-fast',root)
            first=path.read_bytes()
            profiles.select_profile('rtx4090',root)
            second=path.read_bytes()
            profiles.select_profile('rtx4090-fast',root)
        self.assertEqual(path.read_bytes(),first)
        backups=[p.read_bytes() for p in (root/'services/.runtime/config-backups').glob('*.json')]
        self.assertCountEqual(backups,[original,first,second])
        self.assertEqual(templates,{name:(root/f'services/config.{name}.json').read_bytes() for name in profiles.PROFILES})
        with self.assertRaises(ValueError):profiles.select_profile('../private',root)
        self.assertEqual(path.read_bytes(),first)

    def test_fresh_setup_defaults_to_4090_even_on_smaller_gpu(self):
        root=self.higgs_fixture()
        with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('10 GB test GPU',10*1024**3)):
            config=setup.configure()
        self.assertEqual((config['hardware_profile'],config['tts_provider'],config['dialogue_model']),('rtx4090','higgs','gemma-q8'))
        self.assertEqual((config['conversation_language'],config['stt_language']),('cnr','bs'))

    def test_existing_config_without_profile_keeps_legacy_behaviour(self):
        root=self.fixture();(root/'voices').mkdir()
        shutil.copy2(ROOT/'services/config.expressive.example.json',root/'services/config.expressive.example.json')
        (root/'voices/reference.wav').write_bytes(b'audio')
        (root/'voices/reference.json').write_text('{"text":"Reference words."}')
        path=root/'services/config.local.json'
        path.write_text(json.dumps({'tts_provider':'higgs','conversation_language':'cnr','dialogue_model':'gemma'}))
        with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 5090',32*1024**3)):
            config=setup.configure()
        self.assertNotIn('hardware_profile',config)
        for key in ('llm_stable_prefix','llm_compact_delivery','llm_cache_slots','recorded_speech_enabled'):
            self.assertFalse(config.get(key,False),key)
        self.assertEqual(config['conversation_language'],'cnr')

    def test_existing_montenegrin_config_migrates_serbian_whisper_to_bosnian(self):
        root=self.fixture();(root/'voices').mkdir()
        shutil.copy2(ROOT/'services/config.expressive.example.json',root/'services/config.expressive.example.json')
        (root/'voices/reference.wav').write_bytes(b'audio')
        (root/'voices/reference.json').write_text('{"text":"Reference words."}')
        path=root/'services/config.local.json'
        path.write_text(json.dumps({'tts_provider':'higgs','conversation_language':'cnr','stt_language':'sr'}))
        with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 4090',24*1024**3)):
            self.assertEqual(setup.configure()['stt_language'],'bs')
        path.write_text(json.dumps({'tts_provider':'higgs','conversation_language':'en','stt_language':'en'}))
        with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 4090',24*1024**3)):
            self.assertEqual(setup.configure()['stt_language'],'en')

    def higgs_fixture(self):
        root=self.fixture();(root/'voices').mkdir()
        shutil.copy2(ROOT/'services/config.expressive.example.json',root/'services/config.expressive.example.json')
        (root/'voices/reference.wav').write_bytes(b'audio')
        (root/'voices/reference.json').write_text('{"text":"Reference words."}')
        return root

    def test_fresh_setup_on_24gb_gpu_uses_higgs_montenegrin_defaults(self):
        root=self.higgs_fixture()
        with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 4090',24*1024**3)):
            config=setup.configure()
        self.assertEqual((config['tts_provider'],config['conversation_language'],config['stt_language']),('higgs','cnr','bs'))
        self.assertEqual(config['hardware_profile'],'rtx4090')

    def test_retired_profile_or_voice_moves_to_cloned_montenegrin_voices_with_backup(self):
        for old in ({'hardware_profile':'retired-profile','tts_provider':'retired-voice','conversation_language':'en','stt_language':'en'},
                    {'tts_provider':'retired-voice','conversation_language':'en'},
                    {'hardware_profile':'retired-profile','tts_provider':'higgs'}):
            root=self.higgs_fixture();path=root/'services/config.local.json'
            path.write_text(json.dumps(old));before=path.read_bytes()
            with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 4090',24*1024**3)):
                config=setup.configure();again=setup.configure()
            self.assertEqual((config['hardware_profile'],config['tts_provider'],config['conversation_language'],config['stt_language']),('rtx4090','higgs','cnr','bs'))
            self.assertEqual(again,config)
            self.assertEqual([p.read_bytes() for p in (root/'services/.runtime/config-backups').glob('*.json')],[before])

    def test_saved_4090_profiles_are_left_exactly_as_they_are(self):
        for name in profiles.PROFILES:
            root=self.higgs_fixture()
            with patch.object(setup,'ROOT',root),patch.object(setup,'gpu_properties',return_value=('RTX 4090',24*1024**3)):
                profiles.select_profile(name,root);config=setup.configure()
                path=root/'services/config.local.json';before=path.read_bytes();setup.configure()
            self.assertEqual((config['hardware_profile'],path.read_bytes()),(name,before))

    def test_selected_downloads_match_provider_and_exclude_optional_draft(self):
        manifest=json.loads((ROOT/'services/portable-manifest.json').read_text())
        fast=setup.selected_manifest(manifest,profiles.profile_config('rtx4090-fast'))
        self.assertEqual([f['name'] for f in fast['models'][0]['files']],['gemma-4-12b-it-qat-q4_0.gguf'])
        remote=setup.selected_manifest(manifest,profiles.profile_config('rtx4090'))
        self.assertEqual(len(remote['models']),4)
        self.assertEqual([f['name'] for f in remote['models'][0]['files']],['gemma-4-12B-it-Q8_0.gguf'])
        self.assertEqual({m['destination'] for m in fast['models'][1:]},{m['destination'] for m in remote['models'][1:]})

    def test_doctor_still_rejects_4090_bf16_profile_on_10gb_card(self):
        root=self.fixture();profiles.select_profile('rtx4090',root)
        cuda=SimpleNamespace(is_available=lambda:True,is_bf16_supported=lambda:True,
                             get_device_properties=lambda _:SimpleNamespace(name='10 GB test GPU',total_memory=10*1024**3))
        with patch.object(setup,'ROOT',root),patch.dict(sys.modules,{'torch':SimpleNamespace(cuda=cuda),
                'faster_whisper':SimpleNamespace(),'torchaudio':SimpleNamespace(),'transformers':SimpleNamespace(),
                'soundfile':SimpleNamespace(info=lambda _:SimpleNamespace(duration=4))}):
            with self.assertRaisesRegex(RuntimeError,'24 GB VRAM'):
                setup.doctor(False)


if __name__=='__main__':unittest.main()
