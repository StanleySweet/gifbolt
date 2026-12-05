Feature: Native library version

  Scenario: The version is readable and consistent
    Then the native version string matches major.minor.patch
    And the native version is at least 0.0.0
    And the native version is not at least 999.0.0

  Scenario: A null required version is rejected
    Then asking for a null required version fails
