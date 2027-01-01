import unittest

from latency_csv import trial_rows


class TrialRowsTest(unittest.TestCase):
    header = "client,run,sample,ms\n"

    def test_extract_samples(self):
        output = "launcher\n" + self.header + "web,1,1,2.000\r\nstatus\nweb,1,2,15.251\n"
        self.assertEqual(trial_rows(output, "web", 2), [
            {"sample": "1", "ms": "2.000"}, {"sample": "2", "ms": "15.251"}])

    def test_fail_closed(self):
        for content in ["", "web,1,1,nan", "web,1,1,inf", "web,1,1,-2",
                        "web,2,1,25", "web,1,1,0", "desktop,1,1,12",
                        "web,1,1,abc", "web,1,1,2\nweb,1,1,4", "web,1,2,4",
                        self.header + "web,1,1,3", "web,1,1,3\nweb,1,2,4"]:
            with self.subTest(content=content), self.assertRaises(RuntimeError):
                trial_rows(self.header + content, "web", 1)


if __name__ == "__main__":
    unittest.main()
