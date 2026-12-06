@displaysize
Feature: WPF renders the GIF at the size it is displayed

  Scenario: An image smaller than the 500 px GIF gets a bitmap of its own size in device pixels
    Given a 100 x 100 image showing the large GIF
    Then the bitmap is 100 x 100 device pixels
    And the bitmap still lays out at the size of the GIF

  Scenario: An image larger than the GIF keeps the GIF's size
    Given a 700 x 700 image showing the large GIF
    Then the bitmap is 500 x 500 device pixels

  Scenario: Stretch None keeps the GIF's size
    Given a 100 x 100 image with Stretch None showing the large GIF
    Then the bitmap is 500 x 500 device pixels

  Scenario: Switching DownscaleToDisplay off keeps the GIF's size
    Given a 100 x 100 image with DownscaleToDisplay off showing the large GIF
    Then the bitmap is 500 x 500 device pixels

  Scenario: Switching DownscaleToDisplay on and off rebuilds the bitmap
    Given a 100 x 100 image showing the large GIF
    When DownscaleToDisplay is turned off
    Then the bitmap is 500 x 500 device pixels
    When DownscaleToDisplay is turned on
    Then the bitmap is 100 x 100 device pixels

  Scenario: A meaningful resize rebuilds the bitmap after the debounce, a small one does not
    Given a 100 x 100 image showing the large GIF
    When the image is resized to 110 x 110
    Then the bitmap stays 100 x 100 device pixels
    When the image is resized to 200 x 200
    Then the bitmap is 200 x 200 device pixels
    When the image is resized to 900 x 900
    Then the bitmap is 500 x 500 device pixels

  Scenario: A shrunk GIF keeps animating
    Given a 100 x 100 image showing the large GIF
    Then the animation advances past frame 2
