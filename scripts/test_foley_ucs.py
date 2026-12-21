import unittest

from foley_ucs import CATALOGUE, classify


class UcsTests(unittest.TestCase):
    def test_exact_table(self):
        self.assertEqual(len(CATALOGUE), 753)
        self.assertEqual(len({name for name, _ in CATALOGUE.values()}), 82)
        self.assertEqual(CATALOGUE["WOODHndl"], ("WOOD", "HANDLE"))
        for catid, (category, subcategory) in CATALOGUE.items():
            with self.subTest(catid=catid):
                result = classify(f"{catid}_Other sound_Artist_Library.wav")
                self.assertEqual(result["catid"], catid)
                self.assertEqual(result["category"], category)
                self.assertEqual(result["subcategory"], subcategory)
                self.assertFalse(result["review"])

    def test_metadata_precedence_and_conflict(self):
        fields = {"iXML": "<BWFXML><USER><CATID> feethmn </CATID></USER></BWFXML>"}
        result = classify("MECHLtch_Step_Producer_Kit.wav", fields)
        self.assertEqual(result["catid"], "FEETHmn")
        self.assertEqual(result["method"], "metadata")
        self.assertTrue(result["review"])
        self.assertFalse(classify("feet.wav", fields)["review"])
        self.assertTrue(classify("WOODHndl_Crate.wav", {"CatID": "bad-id"})["review"])

    def test_collection_context_beats_material(self):
        result = classify("02_footsteps/wood_48kHz_16bit_0.4s_01_s11.wav")
        self.assertEqual(result["catid"], "FEETHmn")
        self.assertTrue(result["review"])
        self.assertEqual(classify("10_impacts_materials/wood.wav")["catid"], "WOODImpt")
        result = classify("15_nature_weather/4_loop.wav", {"description": "Rain (loopable)"})
        self.assertEqual(result["catid"], "RAIN")
        self.assertTrue(result["review"])

    def test_no_accidental_label(self):
        self.assertTrue(classify("rain_loop.mp3")["review"])
        self.assertEqual(classify("test_001.wav")["catid"], "")
        self.assertEqual(classify("123.wav", {"bext": "Interior thunder recording"})["catid"], "THUN")
        self.assertEqual(classify("123.wav", {"iXML": "<CATID>Unknown</CATID>"})["catid"], "")
        result = classify("Music Boxes/Music Box Wind Up.flac")
        self.assertEqual(result["catid"], "MUSCToy")


if __name__ == "__main__":
    unittest.main()
